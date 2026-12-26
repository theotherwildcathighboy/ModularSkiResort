/*
 * src/hub/QuickRunsControls.tsx - the Resort Planner's controls (code name Quick runs, C# QuickRunsToolSystem): the build dock's step
 * readout, the Runs view rows while the tool is open (QuickRunsRows) and the plan sheet's lifts block (LiftSheetRows / LiftSheetAside).
 * Reads only the non-CORE quickRuns binding (ok panel only). Every knob is a button, so nothing needs a hotkey.
 * Every action is quickRunsSet(key, value) or quickLiftsAct(action, key): C# clamps the value or refuses the call with a notice.
 * Plan text is one short line per item: numbers first, no how-to.
 * Each Button sits in its own Tip (one focusable child per Tooltip FocusBoundary, TreeControls.tsx).
 * Engine notes: EngineNotes/QuickRunsControls.tsx.md
 */
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import { clampGladeLevel, gradeScheme$, hubTriggers, quickRuns$ } from "../bindings";
import { BAND, PLAN_MAP, PLAN_MAP_H, PLAN_MAP_W } from "../bindings";
import type { QuickLiftsAction, QuickRunsChoice, QuickRunsKey, QuickRunsLift, QuickRunsPod, QuickRunsSheetRow, QuickRunsState } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import { GLADE_STOPS, RULE_DIST_M, plannerStepIndex, rejectSummary, sheetParts } from "./hubRules";
import type { PlannerStep } from "./hubRules";
import { HUB_FMT, HUB_LOC, LIFT_TYPE, QUICK_REJECT_TEXT, QUICK_SITE_TEXT, gladeLevelEntry, sentKeyEntry } from "./hubText";
import { Act, BandMarker, Caption, CheckBox, Divider, LocText, Tip, TipLines, ToggleAct, cx, meterArg, numArg, slopeArg, useUnits } from "./parts";
import { EU_CLASS, euCounts, isEuropean } from "./units";
import { SheetNext } from "./SheetNext";
import { Slider } from "./Slider";
import { MAP_COLOR } from "./trailMapRules";
import styles from "./hub.module.scss";

/* QuickRunsRules.TreeLineStepM, and the coarse step. */
const TREE_LINE_STEP = 10;
const TREE_LINE_STEP_COARSE = 50;

/* C# PlanSize. */
const PLAN_NAME: readonly LocEntry[] = [HUB_LOC.quickPlan0, HUB_LOC.quickPlan1, HUB_LOC.quickPlan2];
/* AutoKinds bits as feature chips: Groomed (1) is always on. Snowmaking 4, Night 8, Natural 2. */
const KINDS: ReadonlyArray<[number, LocEntry, LocEntry]> = [
  [4, HUB_LOC.quickKindSnowmaking, HUB_LOC.quickKindSnowmakingTip], [8, HUB_LOC.quickKindNight, HUB_LOC.quickKindNightTip],
  [2, HUB_LOC.quickKindNatural, HUB_LOC.quickKindNaturalTip],
];
const GROUPS: readonly LocEntry[] = [HUB_LOC.quickGroup0, HUB_LOC.quickGroup1, HUB_LOC.quickGroup2, HUB_LOC.quickGroup3];

/* A vanilla tree species: the game's own name key for the prefab (vanilla ships one per tree). The raw prefab name is the fallback
   (C# sends the raw names). */
const treeNameEntry = (prefab: string): LocEntry => ["Assets.NAME[" + prefab + "]", prefab];

const set = (key: QuickRunsKey, value = 0): void => hubTriggers.quickRunsSet(key, value);
const liftsAct = (action: QuickLiftsAction, key = 0): void => hubTriggers.quickLiftsAct(action, key);

/* C# QuickRunsToolSystem.ClusterKey's pod keys (the rest is QUICK_CLUSTER). */
const POD_BEGINNER = "SkiResort.Tooltip.QUICK_POD[Beginner]";
/* The one warning with numbers (C# QuickToolWarning.NoSignSome): N = quickRuns.unbound of M = quickRuns.enabled. */
const WARN_NO_SIGN_SOME = "SkiResort.Tooltip.QUICK_WARN[NoSignSome]";
// The one status that names a rule distance (HUB_FMT.quickStatusTooLarge fills {DIST})
const STATUS_TOO_LARGE = "SkiResort.Tooltip.QUICK_STATUS[TooLarge]";
const POD_MID = "SkiResort.Tooltip.QUICK_POD[MidStation]";
/* The reason a plan sheet row falls back to when C# sends none (the text is in SENT_KEYS). */
const LIFT_WHY_GAME = "SkiResort.Tooltip.QUICK_LIFT_WHY[GAME]";

/* A build in flight (QuickRunsToolSystem.Building): the tool builds runs a chunk at a time until the build is done or stopped. */
function building(q: QuickRunsState): boolean {
  return q.phase === "Emitted" || q.phase === "Retry";
}

/* A tree job in flight: planting, or Undo trees (planting false with a progress total). */
function treeJob(q: QuickRunsState): boolean {
  return q.planting || q.treesTotal > 0;
}

/* C# is busy (a scan, a build or a tree job in flight): every knob waits. Only Stop answers. */
function busy(q: QuickRunsState): boolean {
  return q.phase === "Scanning" || building(q) || treeJob(q);
}

/* The steps in order, the next one highlighted, the ones before it dimmed (hubRules.plannerStepIndex). Two steps carry a fact in a
   tooltip: why Trees come before Lifts, and what happens to a lift that needs a hand fit. No how-to text. */
export const STEP_TEXT: Readonly<Record<PlannerStep, LocEntry>> = {
  region: HUB_LOC.quickStepRegion, scan: HUB_LOC.quickStepScan, build: HUB_LOC.quickStepBuild, trees: HUB_LOC.quickStepTrees, lifts: HUB_LOC.quickStepLifts,
};
export const STEP_TIP: Readonly<Partial<Record<PlannerStep, LocEntry>>> = { trees: HUB_LOC.quickStepTipTrees, lifts: HUB_LOC.quickStepTipLifts };

/** The planner's current step, for the step strip here and the build dock's step readout. */
export function plannerNow(q: QuickRunsState): number {
  const s = q.sheet;
  const liftsStarted = s.rows.some((r) => r.state !== "Proposed" || !!r.step);
  return plannerStepIndex({
    phase: q.phase, corners: q.corners, batchRuns: q.batchRuns, treesPlanted: q.treesUndo > 0, treeJob: treeJob(q),
    liftsToBuild: s.toBuild, liftsRunning: s.running, liftsStarted,
  });
}

/* The step's line: what the tool is doing and the numbers of the region or the preview. */
function StepLines({ q, t }: { q: QuickRunsState; t: Translate }): JSX.Element {
  const lines: JSX.Element[] = [];
  const units = useUnits();   // the site slope in degrees or percent (Options > Slope)
  /* The site verdict: one plain line beside the mix line (Preview) or under the region line (Region step). There is none while the grade is unknown. */
  const siteEntry = q.siteTier >= 1 && q.siteTier <= QUICK_SITE_TEXT.length ? QUICK_SITE_TEXT[q.siteTier - 1] : null;
  const site = siteEntry ? <LocText key="site" entry={siteEntry} args={{ N: slopeArg(q.sitePercent, units) }} /> : null;
  if (q.phase === "Scanning") {
    lines.push(<LocText key="scan" entry={HUB_FMT.quickScanning} args={{ P: numArg(Math.round(q.progress * 100), Unit.Percentage) }} />);
  } else if (q.phase === "Preview") {
    /* The numbers first: the runs by color with the totals, then what the runs cost. The lifts total and the terrain's mix follow */
    return <PreviewLines q={q} t={t} />;
  } else if (building(q)) {
    lines.push(q.buildTotal > 0
      ? <LocText key="build" entry={HUB_FMT.quickBuildProgress} args={{ N: numArg(q.buildDone, Unit.Integer), M: numArg(q.buildTotal, Unit.Integer) }} />
      : <>{t(HUB_LOC.quickBuilding)}</>);
  } else if (q.corners < 3) {
    if (q.corners === 0 && q.canPlanAround) lines.push(<>{t(HUB_LOC.quickAroundLift)}</>);
  } else {
    lines.push(<LocText key="region" entry={HUB_FMT.quickRegion} args={{
      N: numArg(q.corners, Unit.Integer), AREA: numArg(q.areaM2, Unit.Area), MAX: numArg(q.maxAreaM2, Unit.Area), V: meterArg(q.verticalM, Unit.Height, units.lengthImperial),
    }} />);
    if (site) lines.push(site);
  }
  /* The dropped lines explain a failed scan only: a plan's own numbers say enough */
  const dropped = q.phase === "Region" && !!q.status ? rejectSummary(q.rejects) : null;
  if (dropped && dropped.top.length > 0) {
    const list = dropped.top.map((r) => String(r.n) + " " + t(QUICK_REJECT_TEXT[r.bucket])).join(", ");
    lines.push(<LocText key="rejects" entry={HUB_FMT.quickRejects} args={{ N: numArg(dropped.total, Unit.Integer), LIST: list }} />);
  }
  if (q.phase === "Region" && q.batchRuns > 0)
    lines.push(<LocText key="batch" entry={HUB_FMT.quickBatch} args={{ N: numArg(q.batchRuns, Unit.Integer) }} />);
  return (
    <>
      {lines.map((l, i) => <div key={i} className={styles.quickLine}>{l}</div>)}
      {q.phase === "Region" && q.regionState === "Over" && <div className={cx(styles.quickLine, styles.warnText)}>{t(HUB_LOC.quickRegionOver)}</div>}
      <NoticeLines q={q} t={t} />
    </>
  );
}

/* A plan's lines: the runs by color (the cards name them when there is a plan to pick) with the totals, the runs' cost, the lifts total, the terrain's mix. Then the notices. */
function PreviewLines({ q, t }: { q: QuickRunsState; t: Translate }): JSX.Element {
  const mix = q.plan.mountainMix;
  const mixSum = (mix[1] ?? 0) + (mix[2] ?? 0) + (mix[3] ?? 0);
  return (
    <>
      <div className={cx(styles.quickLine, styles.quickLineMix)}>
        {!hasChoice(q) && <BandCounts count={q.count} euGreen={q.euGreen} doubleBlack />}
        <div className={cx(!hasChoice(q) && styles.quickLineTotals)}><LocText entry={HUB_FMT.quickTotals} args={{ N: numArg(q.enabled, Unit.Integer), M: numArg(q.runs, Unit.Integer), T: numArg(q.tracks, Unit.Integer) }} /></div>
      </div>
      <div className={styles.quickLine}>
        <LocText entry={HUB_FMT.quickCost} args={{ FEE: numArg(q.fee, Unit.Money), SKIERS: numArg(q.skiers, Unit.Integer) }} />
      </div>
      <LiftsTotalLine q={q} />
      {mixSum > 0 && (
        <div className={styles.quickLine}>
          <LocText entry={HUB_FMT.quickMixHonest} args={{
            G: numArg(mix[1] ?? 0, Unit.Integer), B: numArg(mix[2] ?? 0, Unit.Integer), K: numArg(mix[3] ?? 0, Unit.Integer),
          }} />
        </div>
      )}
      <NoticeLines q={q} t={t} />
    </>
  );
}

/* There is a plan to pick: the cards show. One plan alone needs no card, the lines below say the same. */
function hasChoice(q: QuickRunsState): boolean {
  return q.phase === "Preview" && q.choices.length > 1;
}

/* The path colors of a small map in the trail map's colors, by PLAN_MAP. European grading splits the greens. */
function mapStrokes(eu: boolean): ReadonlyArray<[number, string]> {
  return [
    [PLAN_MAP.Tracks, MAP_COLOR.thin], [PLAN_MAP.EasyGreen, MAP_COLOR.green], [PLAN_MAP.Green, eu ? MAP_COLOR.blue : MAP_COLOR.green],
    [PLAN_MAP.Blue, eu ? MAP_COLOR.red : MAP_COLOR.blue], [PLAN_MAP.Black, MAP_COLOR.black], [PLAN_MAP.DoubleBlack, eu ? MAP_COLOR.route : MAP_COLOR.black],
  ];
}

/* One plan's small map: the whole mountain as thin lines, the plan's own trails and lifts strong. */
function PlanMap({ c, whole }: { c: QuickRunsChoice; whole: QuickRunsChoice }): JSX.Element {
  const strokes = mapStrokes(isEuropean(useValue(gradeScheme$)));
  const line = (key: string, d: string | undefined, stroke: string, w: number, opacity = 1): JSX.Element | null =>
    d ? <path key={key} d={d} fill="none" stroke={stroke} strokeOpacity={opacity} strokeWidth={w} strokeLinecap="round" strokeLinejoin="round" /> : null;
  return (
    <div className={styles.planCardMap}>
      <svg className={styles.planCardSvg} viewBox={`0 0 ${PLAN_MAP_W} ${PLAN_MAP_H}`}>
        <path d={c.map[PLAN_MAP.Region]} fill="none" stroke={MAP_COLOR.flat} strokeWidth={1.5} />
        {strokes.map(([i, color]) => line("r" + i, whole.map[i], color, 1.5, 0.35))}
        {line("rl", whole.map[PLAN_MAP.Lifts], MAP_COLOR.lift, 1.5, 0.35)}
        {strokes.map(([i, color]) => line("p" + i, c.map[i], color, i === PLAN_MAP.Tracks ? 2 : 3.5))}
        {line("le", c.map[PLAN_MAP.Lifts], MAP_COLOR.edge, 8)}
        {line("l", c.map[PLAN_MAP.Lifts], MAP_COLOR.lift, 5)}
      </svg>
    </div>
  );
}

/* The plans to pick from: name, small map, lifts and trails, the trails by color, the price, the skiers. The picked one has the selected look.
   A pick only switches lifts and trails on and off, the rows below stay the player's. */
function PlanCards({ q, t, wait }: { q: QuickRunsState; t: Translate; wait: boolean }): JSX.Element | null {
  if (!hasChoice(q)) return null;
  const whole = q.choices[q.choices.length - 1];
  return (
    <>
      <div className={styles.planCards}>
        {q.choices.map((c, i) => (
          <div key={c.size} className={cx(styles.planCardSlot, i > 0 && styles.planCardNext)}>
            <Tip tip={<TipLines lines={c.tooDear ? [t(HUB_LOC.quickPlanTooDear), t(HUB_LOC.quickPlanTip)] : [t(HUB_LOC.quickPlanTip)]} />}>
              <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.planCard, c.picked && styles.planCardOn) }} disabled={wait} selected={c.picked} onSelect={() => set("plan", c.size)}>
                <div className={styles.planCardName}>{t(PLAN_NAME[c.size] ?? HUB_LOC.quickPlan2)}</div>
                <PlanMap c={c} whole={whole} />
                <div><LocText entry={HUB_FMT.quickPlanSize} args={{ L: numArg(c.lifts, Unit.Integer), T: numArg(c.trails, Unit.Integer) }} /></div>
                <div className={styles.planCardMix}><BandCounts count={c.count} euGreen={c.euGreen} doubleBlack /></div>
                <div className={cx(styles.planCardPrice, c.tooDear && styles.planCardTooDear)}><LocText entry={HUB_FMT.quickPlanPrice} args={{ COST: numArg(Math.round(c.price / 1000) * 1000, Unit.Money) }} /></div>
                <div className={styles.planCardDim}><LocText entry={HUB_FMT.quickPlanSkiers} args={{ N: numArg(c.skiers, Unit.Integer) }} /></div>
                {c.waits > 0 && <div className={styles.planCardNote}>{t(HUB_LOC.quickLiftWaits)}</div>}
              </Button>
            </Tip>
          </div>
        ))}
      </div>
      {q.choiceEdited && <div className={cx(styles.quickLine, styles.planCardNote)}>{t(HUB_LOC.quickPlanEdited)}</div>}
    </>
  );
}

/* The status, the notice, the warnings (one short line each) and, without a plan, the clusters. */
function NoticeLines({ q, t }: { q: QuickRunsState; t: Translate }): JSX.Element {
  return (
    <>
      {q.status && <div className={cx(styles.quickLine, styles.warnText)}>{q.status === STATUS_TOO_LARGE
        ? <LocText entry={HUB_FMT.quickStatusTooLarge} args={{ DIST: numArg(RULE_DIST_M.plannerScanSide, Unit.Length) }} />
        : t(sentKeyEntry(q.status, HUB_LOC.quickUnavailable))}</div>}
      {q.notice && <div className={styles.quickLine}>{t(sentKeyEntry(q.notice, HUB_LOC.quickUnavailable))}</div>}
      {q.warnings.filter((w) => w !== q.status).map((w) => <div key={w} className={cx(styles.quickLine, styles.warnText)}>{w === WARN_NO_SIGN_SOME
        ? <LocText entry={HUB_FMT.quickNoSignSome} args={{ N: numArg(q.unbound, Unit.Integer), M: numArg(q.enabled, Unit.Integer) }} />
        : t(sentKeyEntry(w, HUB_LOC.quickUnavailable))}</div>)}
      {q.pods.length === 0 && q.clusters.map((c, i) => (
        <div key={"c" + i} className={styles.quickLine}>
          {c.label === POD_BEGINNER ? <LocText entry={HUB_FMT.quickPodBeginner} args={{ N: numArg(c.runs, Unit.Integer) }} />
            : c.label === POD_MID ? <LocText entry={HUB_FMT.quickPodMid} args={{ N: numArg(c.runs, Unit.Integer) }} />
              : <LocText entry={HUB_FMT.quickCluster} args={{ N: numArg(c.runs, Unit.Integer) }} />}
        </div>
      ))}
    </>
  );
}

/* The enabled trails by color: green, blue, black as the map's markers with a number. A switched-on cat track counts green (C#
   HubRules.PlanCountBand). It is the group's green way home and the built list rates it green, so the counts and the built rows agree. A
   pod's row counts double black with black. The plan's totals line (doubleBlack) gives double black its own marker when it has any.
   European grading: green and blue (the Green band split by euGreen), red, black, and the ski route the same way as double
   black. */
function BandCounts({ count, euGreen, doubleBlack }: { count: readonly number[]; euGreen: number; doubleBlack?: boolean }): JSX.Element {
  const eu = isEuropean(useValue(gradeScheme$));
  const db = count[BAND.DoubleBlack] ?? 0;
  const split = !!doubleBlack && db > 0;
  // [key, band, European class or undefined, count]
  const items: Array<[string, number, number | undefined, number]> = [];
  if (eu) {
    const c = euCounts(count, euGreen);
    items.push(["g", BAND.Green, EU_CLASS.Green, c[EU_CLASS.Green]], ["b", BAND.Green, EU_CLASS.Blue, c[EU_CLASS.Blue]]);
  } else {
    items.push(["g", BAND.Green, undefined, count[BAND.Green] ?? 0]);
  }
  items.push(["u", BAND.Blue, undefined, count[BAND.Blue] ?? 0], ["k", BAND.Black, undefined, (count[BAND.Black] ?? 0) + (split ? 0 : db)]);
  if (split) items.push(["d", BAND.DoubleBlack, undefined, db]);
  return (
    <>
      {items.map(([key, band, euClass, n]) => (
        <span key={key} className={styles.planMixItem}>
          <BandMarker band={band} euClass={euClass} />
          {numArg(n, Unit.Integer)}
        </span>
      ))}
    </>
  );
}

/* The cat tracks of a group, beside its band counts (they are in the green count too). */
function TrackCount({ n }: { n: number }): JSX.Element {
  return <span className={styles.planMixItem}><LocText entry={HUB_FMT.quickTracksN} args={{ N: numArg(n, Unit.Integer) }} /></span>;
}

/* A toggle row: a check box and two lines, and a third in the warning style while the row has something to warn about (how its line builds).
   The whole row is the button (Tip around Button, one focusable child per Tooltip). */
function PlanRow({ on, tip, wait, onSelect, first, second, third }: {
  on: boolean; tip?: string; wait: boolean; onSelect: () => void; first: JSX.Element; second: JSX.Element; third?: JSX.Element | null;
}): JSX.Element {
  return (
    <Tip tip={tip}>
      <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.planRow, !on && styles.planRowOff) }} disabled={wait} selected={on} onSelect={onSelect}>
        <CheckBox on={on} />
        <div className={styles.planRowText}>
          <div>{first}</div>
          <div className={styles.planRowSub}>{second}</div>
          {third && <div className={cx(styles.planRowSub, styles.warnText)}>{third}</div>}
        </div>
      </Button>
    </Tip>
  );
}

function verdictText(key: string, t: Translate): string {
  return key ? t(sentKeyEntry(key, HUB_LOC.quickUnavailable)) : "";
}

function LiftPlanRow({ l, pod, t, wait }: { l: QuickRunsLift; pod: QuickRunsPod | undefined; t: Translate; wait: boolean }): JSX.Element {
  const type = LIFT_TYPE[l.typeKey];
  const id = l.origin === 1 ? t(HUB_LOC.quickLiftIdPinned) : "P" + String(l.ordinal);
  const imperial = useUnits().lengthImperial;   // The map label's rounding (meterArg), never feet of a rounded meter
  const first = (
    <LocText entry={HUB_FMT.quickLiftLine} args={{
      ID: id, TYPE: type ? t(type) : l.typeKey, LENGTH: meterArg(l.lengthM, Unit.Length, imperial), RISE: meterArg(l.riseM, Unit.Height, imperial),
    }} />
  );
  const second = (
    <>
      {pod && <BandCounts count={pod.count} euGreen={pod.euGreen} />}
      {pod && pod.tracks > 0 && <TrackCount n={pod.tracks} />}
      {l.homeKey && <span className={styles.planMixItem}>{verdictText(l.homeKey, t)}</span>}
    </>
  );
  /* How the line builds (a planned line, not a pinned lift): one tower over its limit still builds and flags the row, else it waits for the player */
  const third = l.origin === 1 ? null : l.flagged ? <>{t(HUB_LOC.quickLiftFlagged)}</> : l.waits ? <>{t(HUB_LOC.quickLiftWaits)}</> : null;
  return <PlanRow on={l.on} wait={wait} onSelect={() => set("lift", l.key)} first={first} second={second} third={third} />;
}

/* "Other runs": the group no lift starts (links between lifts, ways home, runs without a lift). */
function OtherRunsRow({ p, t, wait }: { p: QuickRunsPod; t: Translate; wait: boolean }): JSX.Element {
  /* The lift rows' shape: the name, then the band counts and the cat tracks */
  const second = <><BandCounts count={p.count} euGreen={p.euGreen} />{p.tracks > 0 && <TrackCount n={p.tracks} />}</>;
  return <PlanRow on={p.on} wait={wait} onSelect={() => set("pod", p.key)} first={<>{t(HUB_LOC.quickOtherRuns)}</>} second={second} />;
}

/* The plan's rows: one per lift (with the band counts and cat tracks of the group it starts, and its way home), then "Other runs". The totals,
   the lifts total and the terrain's mix are the step lines above (PreviewLines). No box of its own: the Runs view scrolls as a whole.
   Nothing is drawn without a plan. */
function PlanRows({ q, t, wait }: { q: QuickRunsState; t: Translate; wait: boolean }): JSX.Element | null {
  if (q.phase !== "Preview" || (q.pods.length === 0 && q.planLifts.length === 0)) return null;
  return (
    <>
      {q.planLifts.map((l) => (
        <LiftPlanRow key={"l" + l.id} l={l} pod={q.pods.find((x) => x.id === l.pod)} t={t} wait={wait} />
      ))}
      {q.pods.filter((x) => x.liftId < 0).map((x) => <OtherRunsRow key={"p" + x.id} p={x} t={t} wait={wait} />)}
    </>
  );
}

function TreeRowsQuick({ q, t, wait }: { q: QuickRunsState; t: Translate; wait: boolean }): JSX.Element {
  const level = clampGladeLevel(q.treeLevel);
  const none = q.treeLine < 0 || q.treeLine > q.groundMax;
  const line = none ? q.groundMax + TREE_LINE_STEP : q.treeLine;
  const imperial = useUnits().lengthImperial;   // An elevation, rounded as the map labels round it (meterArg)
  const nSpecies = q.speciesNames.length;
  const speciesName = q.species >= 0 && q.species < nSpecies ? t(treeNameEntry(q.speciesNames[q.species])) : t(HUB_LOC.quickSpeciesGroup);
  const step = (d: number): void => set("species", q.species + d < -1 ? nSpecies - 1 : q.species + d >= nSpecies ? -1 : q.species + d);
  return (
    <>
      <div className={styles.quickRow}>
        <Caption text={t(HUB_LOC.quickTreesCaption)} />
        <ToggleAct label={t(HUB_LOC.quickTrees)} tip={t(HUB_LOC.quickTreesTip)} on={q.trees} disabled={wait} onSelect={() => set("trees", q.trees ? 0 : 1)} />
        {q.trees && (
          <>
            {treeJob(q)
              ? <Act label={t(HUB_LOC.quickStop)} tip={t(HUB_LOC.quickStopTip)} next onSelect={() => set("stop")} />
              : <Act label={t(HUB_LOC.quickPlant)} tip={t(HUB_LOC.quickPlantTip)} next disabled={wait || (q.plant <= 0 && q.remove <= 0)} onSelect={() => set("plant")} />}
            <Act label={t(HUB_LOC.quickTreesUndo)} tip={t(HUB_LOC.quickTreesUndoTip)} next disabled={wait || q.treesUndo <= 0} onSelect={() => set("treesUndo")} />
          </>
        )}
      </div>
      {q.trees && (
        <>
          <div className={styles.quickRow}>
            <Caption text={t(HUB_LOC.quickTreeDensity)} />
            <Slider ticks stops={GLADE_STOPS} value={level} disabled={wait} format={(l) => `${l} · ${t(gladeLevelEntry(l))}`}
              samples={GLADE_STOPS.map((l) => `${l} · ${t(gladeLevelEntry(l))}`)} onCommit={(l) => set("level", l)} />
          </div>
          <div className={styles.quickRow}>
            <Caption text={t(HUB_LOC.quickTreeLine)} />
            <Act label="–50" tip={t(HUB_LOC.quickLower)} disabled={wait} onSelect={() => set("treeLine", line - TREE_LINE_STEP_COARSE)} />
            <Act label="–10" tip={t(HUB_LOC.quickLower)} next disabled={wait} onSelect={() => set("treeLine", line - TREE_LINE_STEP)} />
            <Tip tip={t(HUB_LOC.quickTreeLineTip)}>
              <div className={styles.stepValue}>{none ? t(HUB_LOC.quickTreeLineNone) : meterArg(q.treeLine, Unit.Height, imperial)}</div>
            </Tip>
            <Act label="+10" tip={t(HUB_LOC.quickHigher)} disabled={wait || none} onSelect={() => set("treeLine", line + TREE_LINE_STEP)} />
            <Act label="+50" tip={t(HUB_LOC.quickHigher)} next disabled={wait || none} onSelect={() => set("treeLine", line + TREE_LINE_STEP_COARSE)} />
          </div>
          <div className={styles.quickRow}>
            <Caption text={t(HUB_LOC.quickSpeciesCaption)} />
            {GROUPS.map((e, i) => (
              <Act key={i} label={t(e)} next={i > 0} on={q.species < 0 && q.group === i} disabled={wait}
                onSelect={() => set("group", i)} />
            ))}
          </div>
          <div className={styles.quickRow}>
            <Caption text="" />
            <Act label="←" tip={t(HUB_LOC.quickSpeciesTip)} disabled={wait || nSpecies === 0} onSelect={() => step(-1)} />
            <div className={cx(styles.stepValue, styles.quickSpecies)}>{speciesName}</div>
            <Act label="→" tip={t(HUB_LOC.quickSpeciesTip)} disabled={wait || nSpecies === 0} onSelect={() => step(1)} />
          </div>
          <div className={styles.quickLine}>
            {q.planting && q.treesTotal > 0
              ? <LocText entry={HUB_FMT.quickPlantProgress} args={{ N: numArg(q.treesDone, Unit.Integer), M: numArg(q.treesTotal, Unit.Integer) }} />
              : treeJob(q)
              ? <LocText entry={HUB_FMT.quickRemoveProgress} args={{ N: numArg(q.treesDone, Unit.Integer), M: numArg(q.treesTotal, Unit.Integer) }} />
              : q.treesCost > 0
              ? <LocText entry={HUB_FMT.quickTreeCountsCost} args={{ P: numArg(q.plant, Unit.Integer), R: numArg(q.remove, Unit.Integer), FEE: numArg(q.treesCost, Unit.Money) }} />
              : <LocText entry={HUB_FMT.quickTreeCounts} args={{ P: numArg(q.plant, Unit.Integer), R: numArg(q.remove, Unit.Integer) }} />}
          </div>
        </>
      )}
    </>
  );
}

/* ---- the plan sheet's lifts block ---------------------------------------------------------------------------------------- */

/* The planner has a scan, a preview or a build in progress (C# ResortLiftBuildSystem.HubAct refuses the lift calls then too): building a lift
   would take the tool from the planner and drop its preview. */
function plannerBusy(q: QuickRunsState): boolean {
  return q.phase !== "Region" || q.planting;
}

/* The block shows when the sheet has a lift to build or a built one without power (sheetParts), except while the planner scans or previews: a preview has its own lift rows and a new scan replaces
   the sheet. The lifts total still shows in the preview (LiftsTotalLine, PlanRows). */
export function sheetShows(q: QuickRunsState | undefined): boolean {
  if (!q || q.phase === "Preview" || q.phase === "Scanning") return false;
  const { list, next } = sheetParts(q.sheet);
  return list.length > 0 || next.length > 0;
}

/* The lifts total, apart from the runs total: the lifts switched on and not built out of those not built, and what they cost. */
function LiftsTotalLine({ q }: { q: QuickRunsState }): JSX.Element | null {
  const s = q.sheet;
  if (s.unbuilt > 0)
    return (
      <div className={styles.quickLine}>
        <LocText entry={HUB_FMT.quickLiftsTotal} args={{ N: numArg(s.toBuild, Unit.Integer), M: numArg(s.unbuilt, Unit.Integer), COST: numArg(s.cost, Unit.Money) }} />
      </div>
    );
  return null;
}

/* A row's state as a line, and whether it is a caution (a refusal, a lift waiting for the player, or a built line with a flagged tower). */
function sheetState(r: QuickRunsSheetRow, t: Translate): { text: JSX.Element | string; warn: boolean } {
  const why = (): string => t(sentKeyEntry(r.reasonKey || LIFT_WHY_GAME, HUB_LOC.quickUnavailable));
  /* Task 2c-l: the over-limit tower's numbers (a flagged or waiting row, before the build from the plan, after it from the queue) */
  const towerArgs = () => ({
    TOWER: numArg(r.overLimitTower, Unit.Integer), BEND: numArg(Math.round(r.overLimitBendDeg), Unit.Integer), CAP: numArg(Math.round(r.overLimitCapDeg), Unit.Integer),
  });
  if (r.step === "building") return { text: t(HUB_LOC.quickLiftBuilding), warn: false };
  if (r.step === "queued") return { text: t(HUB_LOC.quickLiftQueued), warn: false };
  switch (r.state) {
    case "Built":
      if (r.overLimitTowers > 0)
        return {
          text: <LocText entry={HUB_FMT.quickLiftBuiltFlagged} args={{
            TOWER: numArg(r.overLimitTower, Unit.Integer), BEND: numArg(Math.round(r.overLimitBendDeg), Unit.Integer), CAP: numArg(Math.round(r.overLimitCapDeg), Unit.Integer),
          }} />,
          warn: true,
        };
      return { text: t(HUB_LOC.quickLiftBuilt), warn: false };
    case "Refused": return { text: <LocText entry={HUB_FMT.quickLiftRefused} args={{ WHY: why() }} />, warn: true };
    case "NeedsFitting":
      if (r.overLimitTowers > 0 && r.reasonKey.endsWith("[PLAN_TRAIN]")) return { text: <LocText entry={HUB_FMT.quickLiftFittingAt} args={towerArgs()} />, warn: true };
      return { text: <LocText entry={HUB_FMT.quickLiftFitting} args={{ WHY: why() }} />, warn: true };
    case "StationsPlaced":
      return r.reasonKey ? { text: <LocText entry={HUB_FMT.quickLiftPlacedWhy} args={{ WHY: why() }} />, warn: true }
        : { text: t(HUB_LOC.quickLiftPlaced), warn: false };
    default:
      /* Not built yet: say how the line will build when the plan says so. A lift switched off says only that */
      /* Task 2c-l: the reason and numbers before the build, the sentence the row shows after it */
      if (r.on && r.flagged)
        return r.overLimitTowers > 0 ? { text: <LocText entry={HUB_FMT.quickLiftFlaggedAt} args={towerArgs()} />, warn: true }
          : { text: t(HUB_LOC.quickLiftFlagged), warn: true };
      if (r.on && r.waits) {
        if (r.overLimitTowers > 0 && r.reasonKey.endsWith("[PLAN_TRAIN]")) return { text: <LocText entry={HUB_FMT.quickLiftFittingAt} args={towerArgs()} />, warn: true };
        if (r.reasonKey) return { text: <LocText entry={HUB_FMT.quickLiftFitting} args={{ WHY: why() }} />, warn: true };
        return { text: t(HUB_LOC.quickLiftWaits), warn: true };
      }
      return { text: t(r.on ? HUB_LOC.quickLiftProposed : HUB_LOC.quickLiftOff), warn: false };
  }
}

/* One lift of the sheet: the lift line with its cost, its state (and the reason), and its Build button while it can be built. A lift left out
   of the plan dims. The row is not a toggle: the plan's switches are in the preview (PlanRows). */
function SheetRow({ r, t, blocked }: { r: QuickRunsSheetRow; t: Translate; blocked: boolean }): JSX.Element {
  const type = LIFT_TYPE[r.typeKey];
  const state = sheetState(r, t);
  const canBuild = r.state !== "Built" && !r.step;
  const imperial = useUnits().lengthImperial;   // As LiftPlanRow
  const sub = <div className={cx(styles.planRowSub, state.warn && styles.warnText)}>{state.text}</div>;
  /* A flagged built line says where its tower stands (one text node: a <LocText>) */
  const flagTip = r.state === "Built" && r.overLimitTowers > 0 && !r.step
    ? <TipLines lines={[<LocText entry={HUB_FMT.quickLiftFlagTip} args={{ TOWER: numArg(r.overLimitTower, Unit.Integer), ALONG: meterArg(r.overLimitAlongM, Unit.Length, imperial) }} />]} />
    : undefined;
  return (
    <div className={cx(styles.sheetRow, !r.on && r.state !== "Built" && styles.planRowOff)}>
      <div className={styles.planRowText}>
        <div>
          <LocText entry={HUB_FMT.quickSheetLine} args={{
            ID: r.name, TYPE: type ? t(type) : r.typeKey, LENGTH: meterArg(r.lengthM, Unit.Length, imperial),
            RISE: meterArg(r.riseM, Unit.Height, imperial), COST: numArg(r.cost, Unit.Money),
          }} />
        </div>
        {flagTip ? <Tip tip={flagTip}>{sub}</Tip> : sub}
      </div>
      {canBuild && <Act label={t(HUB_LOC.quickLiftBuild)} tip={t(HUB_LOC.quickLiftBuildTip)} next disabled={blocked} onSelect={() => liftsAct("build", r.key)} />}
    </div>
  );
}

/* The block: Build lifts (Stop while the queue runs) and Clear list, the progress, the notice of a refused call, the lifts total, the rows, then
   what comes next. */
function LiftSheetBlock({ q, t }: { q: QuickRunsState; t: Translate }): JSX.Element | null {
  if (!sheetShows(q)) return null;
  const s = q.sheet;
  const blocked = plannerBusy(q);
  const { list, next } = sheetParts(s);
  if (list.length === 0) return <SheetNext rows={next} t={t} />;
  return (
    <>
      <div className={styles.quickRow}>
        {s.running
          ? <Act label={t(HUB_LOC.quickStop)} tip={t(HUB_LOC.quickLiftsStopTip)} disabled={s.stopping} onSelect={() => liftsAct("stop")} />
          : <Act label={t(HUB_LOC.quickLiftsBuild)} tip={t(HUB_LOC.quickLiftsBuildTip)} disabled={blocked || s.toBuild <= 0} onSelect={() => liftsAct("buildAll")} />}
        <Act label={t(HUB_LOC.quickLiftsClear)} tip={t(HUB_LOC.quickLiftsClearTip)} next disabled={blocked || s.running} onSelect={() => liftsAct("clear")} />
      </div>
      {s.running && s.total > 0 && (
        <div className={styles.quickLine}>
          {s.stopping
            ? <LocText entry={HUB_FMT.quickStoppingLift} args={{ N: numArg(s.index, Unit.Integer), M: numArg(s.total, Unit.Integer) }} />
            : <LocText entry={HUB_FMT.quickBuildingLift} args={{ N: numArg(s.index, Unit.Integer), M: numArg(s.total, Unit.Integer) }} />}
        </div>
      )}
      {s.notice && <div className={styles.quickLine}>{t(sentKeyEntry(s.notice, HUB_LOC.quickUnavailable))}</div>}
      <LiftsTotalLine q={q} />
      <div className={styles.sheetList}>
        {list.map((r) => <SheetRow key={"s" + r.key} r={r} t={t} blocked={blocked} />)}
      </div>
      {next.length > 0 && <SheetNext rows={next} t={t} />}
    </>
  );
}

/* The block with the planner closed (RunsView draws it at the top of the Runs view when sheetShows). */
export function LiftSheetRows(): JSX.Element | null {
  const t = useT();
  const q = useValue(quickRuns$);
  return <LiftSheetBlock q={q} t={t} />;
}

/* The plan sheet's lifts at the top of the Lifts view while the planner is closed. The lift tool the queue leaves open for a hand fit
   turns the hub to the Lifts view (HubPanel RunsTabFollow), and the lifts still to build stay in reach there. */
export function LiftSheetAside(): JSX.Element | null {
  const t = useT();
  const q = useValue(quickRuns$);
  if (!q || q.active || !sheetShows(q)) return null;
  return <><LiftSheetBlock q={q} t={t} /><Divider /></>;
}

/* The Runs view's top rows while the Quick runs tool is open (RunsView draws TreeRows otherwise). */
export function QuickRunsRows(): JSX.Element {
  const t = useT();
  const q = useValue(quickRuns$);
  const wait = busy(q);
  const preview = q.phase === "Preview";
  return (
    <>
      <div className={styles.quickRow}>
        <Button focusKey={FOCUS_DISABLED} variant="flat" className={cx(styles.treeToolButton, styles.buttonOn)} selected onSelect={() => hubTriggers.quickRunsToggle()}>
          {t(HUB_LOC.quickTool)}
        </Button>
        <div className={styles.treeRowSpacer} />
        <Act label={t(HUB_LOC.quickScan)} disabled={wait || q.corners < 3 || q.regionState === "Over"} onSelect={() => set("scan")} />
        <Act label={t(HUB_LOC.quickBuild)} tip={t(HUB_LOC.quickBuildTip)} next disabled={!preview || q.enabled <= 0} onSelect={() => set("build")} />
        <Act label={t(HUB_LOC.quickUndo)} tip={t(HUB_LOC.quickUndoTip)} next disabled={wait || q.batchRuns <= 0} onSelect={() => set("undo")} />
        {building(q) && <Act label={t(HUB_LOC.quickStop)} tip={t(HUB_LOC.quickStopTip)} next onSelect={() => set("stop")} />}
      </div>
      <PlanCards q={q} t={t} wait={wait} />
      <StepLines q={q} t={t} />
      <div className={styles.quickRow}>
        <Caption text={t(HUB_LOC.quickKindsCaption)} />
        <div className={styles.quickToggleCol}>
          {KINDS.map(([bit, e, tip]) => (
            <ToggleAct key={bit} label={t(e)} tip={t(tip)} on={(q.kinds & bit) !== 0} disabled={wait} onSelect={() => set("kind", bit)} />
          ))}
        </div>
      </div>
      <TreeRowsQuick q={q} t={t} wait={wait} />
      <LiftSheetBlock q={q} t={t} />
      <div className={styles.planList}>
        <PlanRows q={q} t={t} wait={wait} />
      </div>
    </>
  );
}
