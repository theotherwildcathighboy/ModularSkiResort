/*
 * src/hub/RunsView.tsx - the Runs view: the season line, the piste-map toggle and the run list of the shown ski area, above them the planner.
 * One list, no pager (this view and Lifts are the two that may scroll), a fold per rating (hubRules.trailGroups). A picked trail opens its card under its row.
 * The piste-map check box shows C#'s value (pisteMap$), never a guess: a click sends setPisteMap(!value), and C# pushes the answer.
 * RunLine sends hoverRun on enter (dedup); leaving the list and unmounting send Null once (HubPanel covers the area switch and unmount).
 * The joins (runLive by entityId, lift names by LiftRow.entity) are memoized, so a live push re-renders only the rows that moved.
 * Panel file: subscribes selectedResort$, runs$, runLive$, resortLive$, resortStars$, lifts$, liftRiders$, pisteMap$, city$, quickRuns$, convert$ and drawRun$,
 * and the locals focused$ and reshapeRun$.
 * Engine notes: EngineNotes/RunsView.tsx.md
 */
import { useCallback, useEffect, useMemo } from "react";
import type { RefObject } from "react";
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { BAND, NULL_ENTITY, OPEN_STATE, RUN_HAZARD, STAR_PART, city$, convert$, drawRun$, entityId, gradeScheme$, isNullEntity, joinRefused$, sameEntity, hubTriggers, liftRiders$, lifts$, pisteMap$, quickRuns$, resortLive$, resortStars$, runLive$, runs$, selectedResort$ } from "../bindings";
import type { Entity } from "cs2/utils";
import type { RunRow } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry } from "../l10n";
import { TRAILS_FOLDED_FROM, areaTrailsNight, convertWaiting, liveOf, parkUncounted, closedTrailsStay, pickFolds, runLiveMap, todaySummer, trailGroups, trailHazardShown, trailListOrder, trailNightMin, trailStateShown } from "./hubRules";
import type { TrailGroup } from "./hubRules";
import { Fold } from "./fit";
import { NO_FOCUS, focused$, reshapeRun$, sendHoverRun, showFold } from "./hubState";
import { CardRow, useOpenCard } from "./CardRow";
import { HUB_LOC, bandEntry } from "./hubText";
import { BandMarker, CheckBox, Divider, Tip, cx, useNumberSamples, useRowRename } from "./parts";
import { RunHeader, RunLine, ToggleLegend, runTitle } from "./RunList";
import { LiftSheetRows, QuickRunsRows, sheetShows } from "./QuickRunsControls";
import { RunPropRows } from "./RunPropControls";
import { SeasonDates } from "./SeasonDates";
import { euClassOf, isEuropean } from "./units";
import { liftsOf, runsOf } from "./resortData";
import { starGain, starsOf } from "./starRules";
import styles from "./hub.module.scss";

/** A run row's rename id. */
const runId = (row: RunRow): string => entityId(row.entity);
const NO_JOINS = { top: null, bottom: null, refused: null };

/** A group's name: its rating as the row's tooltip names it. */
const groupName = (g: TrailGroup<RunRow>, scheme: number): LocEntry =>
  g.cat ? HUB_LOC.trailGroupTracks : g.band === BAND.Unrateable ? HUB_LOC.trailGroupUnrateable : bandEntry(g.band, scheme, g.gradePct);

/** `shown`: false while the small card of a tool hides the page. */
export function RunsView({ listRef, shown }: { listRef: RefObject<HTMLDivElement>; shown: boolean }): JSX.Element {
  const t = useT();
  const samples = useNumberSamples();
  const selected = useValue(selectedResort$);
  const runs = useValue(runs$);
  const refused = useValue(joinRefused$);
  const runLive = useValue(runLive$);
  const lifts = useValue(lifts$);
  const riders = useValue(liftRiders$);
  const pisteMap = useValue(pisteMap$);
  const city = useValue(city$);
  const focused = useValue(focused$);
  const quick = useValue(quickRuns$);
  const draw = useValue(drawRun$);
  const stars = useValue(resortStars$);
  const reshape = useValue(reshapeRun$);
  const convert = convertWaiting(useValue(convert$));
  const { renaming, onPen, onRename, onRenameClose } = useRowRename(runId);

  const liveMap = useMemo(() => runLiveMap(runLive), [runLive]);
  const liftNames = useMemo(() => {
    const m = new Map<string, string>();
    for (const l of lifts ?? []) if (l) m.set(entityId(l.entity), l.name);
    return m;
  }, [lifts]);

  // A view switch unmounts this view: clear the hover in C# once.
  useEffect(() => () => sendHoverRun(NULL_ENTITY), []);

  const onPick = useCallback((row: RunRow) => {
    reshapeRun$.update(NULL_ENTITY);
    const f = focused$.value;
    if (pickFolds(f.kind === "run" ? entityId(f.entity) : "", runId(row))) {
      focused$.update(NO_FOCUS);   // a second click on the picked row folds its detail, as in the Lifts list
      return;
    }
    focused$.update({ kind: "run", entity: row.entity, top: NULL_ENTITY });
    hubTriggers.focusRun(row.entity);
  }, []);

  const rows = useMemo(() => trailListOrder(runsOf(runs, selected)), [runs, selected]);   // Numbered trails by number, the cat tracks last
  const scheme = useValue(gradeScheme$);
  const groups = useMemo(() => trailGroups(rows, isEuropean(scheme) ? euClassOf : null), [rows, scheme]);
  const foldView = rows.length >= TRAILS_FOLDED_FROM ? "trailsMany" : "trails";
  const areaLive = useValue(resortLive$);
  const seasonLive = isNullEntity(selected) ? null : liveOf(areaLive, selected);
  const offSeason = todaySummer(liveOf(areaLive, selected));   // On toggles read on-but-idle off-season
  // The area is closed for the night: the trail text leads with it. Not out of the season
  // (hubRules.trailsNightClosed: the area's lift hours first, whatever the lifts do)
  const night = areaTrailsNight(liveOf(areaLive, selected), liftsOf(lifts, selected), riders, selected);
  const nightOf = (r: RunRow): number => trailNightMin(night, liveOf(areaLive, selected), r.lightSpacingM > 0);   // no lights: from sunset on
  // Out of the season (not ResortLive.summer alone, which only says no trail counts open): a closed trail reads off-season
  const closedSeason = closedTrailsStay(liveOf(areaLive, selected));
  const focusedId = focused.kind === "run" ? entityId(focused.entity) : "";
  const gating = city.snowGating;

  // A picked trail always shows its row: its group opens. Closing that group afterwards stays the player's choice.
  const focusedGroup = focusedId ? groups.find((g) => g.rows.some((r) => entityId(r.entity) === focusedId))?.id ?? "" : "";
  useEffect(() => { if (focusedGroup !== "") showFold(foldView, focusedGroup); }, [focused, focusedGroup, foldView]);
  // A group's result: its open trails out of all, as the Trails tile counts them ("4" while the counts are not there yet)
  const openOf = (of: readonly RunRow[]): string => {
    let open = 0;
    for (const r of of) {
      const l = liveMap.get(entityId(r.entity));
      if (!l) return String(of.length);
      if (trailStateShown(l.openState, trailHazardShown(l, nightOf(r)) !== RUN_HAZARD.None, nightOf(r)) === OPEN_STATE.Open) open++;
    }
    return `${open} / ${of.length}`;
  };

  const focusedRow = focusedId ? rows.find((r) => r.entity && entityId(r.entity) === focusedId) : undefined;
  const reshaping = !!focusedRow && draw.active && sameEntity(reshape, focusedRow.entity);
  const parkWhy = focusedRow ? parkUncounted(focusedRow, liveMap.get(focusedId)?.openState) : null;
  // What the picked trail's card reads beside its row: its live row and the lift that serves it
  const focusedLive = focusedId ? liveMap.get(focusedId) : undefined;
  const focusedLift = focusedRow && focusedRow.served ? liftNames.get(entityId(focusedRow.servedBy)) : undefined;
  // the trails its loose ends stop short of (the row's Join loose end): null = that end has none; any area's trail can be the other
  const joinName = (e: Entity | undefined): string | null => {
    if (isNullEntity(e)) return null;
    const r = (runs ?? []).find((x) => x && sameEntity(x.entity, e));
    return r ? runTitle(r, t) : "–";
  };
  const joins = focusedRow ? {
    top: joinName(focusedRow.joinTop), bottom: joinName(focusedRow.joinBottom),
    refused: refused.why !== "" && sameEntity(refused.trail, focusedRow.entity) ? refused : null,   // why the last Connect did nothing
  } : NO_JOINS;
  const detail = focusedRow ? <RunPropRows key={focusedId} row={focusedRow} editing={reshaping} draw={draw} parkWhy={parkWhy} live={focusedLive} liftName={focusedLift} gating={gating} night={nightOf(focusedRow)} closedSeason={closedSeason} joins={joins} gain={starGain(starsOf(stars, selected), STAR_PART.Trail)} convert={convert} /> : null;
  useOpenCard(listRef, focusedRow ? focusedId : "", focused, focusedGroup, shown);
  // Above the list: the planner. The lifts of its plan sheet stay while it is closed (the open planner draws them itself).
  const planner = quick?.active ? <QuickRunsRows /> : sheetShows(quick) ? <LiftSheetRows /> : null;

  const toggle = (
    <Tip tip={t(HUB_LOC.pisteMapTip)}>
      <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.pisteToggle }} selected={pisteMap} onSelect={() => hubTriggers.setPisteMap(!pisteMap)}>
        <CheckBox on={pisteMap} />
        {t(HUB_LOC.pisteMap)}
      </Button>
    </Tip>
  );

  return (
    <>
      {planner && <>{planner}<Divider /></>}
      {city.snowVisualsOff && (
        <>
          <div className={styles.noteArea}><div className={styles.note1}>{t(HUB_LOC.runsNoteSnowVisuals)}</div></div>
          <Divider />
        </>
      )}
      {gating && seasonLive && <SeasonDates key={entityId(selected)} sign={selected} live={seasonLive} t={t} />}
      {/* The ground colors toggle is a control of the list, right aligned above it, not a column header. the key to the toggle
          columns at its left (only with rows to read) */}
      <div className={styles.pisteRow}>{rows.length > 0 ? <ToggleLegend t={t} /> : null}{toggle}</div>
      <RunHeader t={t} samples={samples} />
      {rows.length === 0 ? (
        <div className={styles.dimLine}>{t(HUB_LOC.runsEmpty)}</div>
      ) : (
        <div ref={listRef} className={cx(styles.list, styles.listAll)} onMouseLeave={() => sendHoverRun(NULL_ENTITY)}>
          {groups.map((g) => (
            <Fold key={g.id} view={foldView} id={g.id} header
              label={<div className={styles.runGroup}><BandMarker band={g.band} gradePct={g.gradePct} catTrack={g.cat} /><div className={styles.infoLabelText}>{t(groupName(g, scheme))}</div></div>}
              value={openOf(g.rows)}>
              {g.rows.map((row, i) => {
                const id = row.entity ? entityId(row.entity) : `row-${i}`;
                return (
                  <CardRow key={id} id={id} onEnter={() => sendHoverRun(row.entity)} row={<RunLine
                    row={row}
                    live={liveMap.get(id)}
                    liftName={row.served ? liftNames.get(entityId(row.servedBy)) : undefined}
                    t={t}
                    samples={samples}
                    focused={id === focusedId}
                    renaming={id === renaming}
                    gating={gating}
                    offSeason={offSeason}
                    night={nightOf(row)}
                    closedSeason={closedSeason}
                    joinTop={joinName(row.joinTop)}
                    joinBottom={joinName(row.joinBottom)}
                    onPick={onPick}
                    onPen={onPen}
                    onRename={onRename}
                    onRenameClose={onRenameClose}
                  />}>{id === focusedId && detail}</CardRow>
                );
              })}
            </Fold>
          ))}
        </div>
      )}
    </>
  );
}
