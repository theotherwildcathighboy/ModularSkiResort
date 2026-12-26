/*
 * src/hub/RunsView.tsx - the Runs view: one context area, the season line, the piste-map toggle and the run list of the shown ski area.
 * One list, no pager (this view and Lifts are the two that may scroll).
 * The piste-map check box shows C#'s value (pisteMap$), never a guess: a click sends setPisteMap(!value), and C# pushes the answer.
 * RunLine sends hoverRun on enter (dedup); leaving the list and unmounting send Null once (HubPanel covers the area switch and unmount).
 * The joins (runLive by entityId, lift names by LiftRow.entity) are memoized, so a live push re-renders only the rows that moved.
 * Panel file: subscribes selectedResort$, runs$, runLive$, resortLive$, lifts$, liftRiders$, pisteMap$, city$, quickRuns$ and drawRun$, and the
 * locals focused$ and reshapeRun$.
 * Engine notes: EngineNotes/RunsView.tsx.md
 */
import { Fragment, useCallback, useEffect, useMemo } from "react";
import type { RefObject } from "react";
import { useValue } from "cs2/api";
import { Unit } from "cs2/l10n";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { NULL_ENTITY, city$, drawRun$, entityId, isNullEntity, joinRefused$, sameEntity, hubTriggers, liftRiders$, lifts$, pisteMap$, quickRuns$, resortLive$, runLive$, runs$, selectedResort$ } from "../bindings";
import type { Entity } from "cs2/utils";
import type { RunRow } from "../bindings";
import { useT } from "../l10n";
import { areaTrailsNight, isCatTrackRow, liveOf, parkUncounted, closedTrailsStay, runLiveMap, todaySummer, trailListOrder, trailNightMin } from "./hubRules";
import { focused$, reshapeRun$, sendHoverRun } from "./hubState";
import { HUB_FMT, HUB_LOC } from "./hubText";
import { CheckBox, Divider, LocText, Tip, cx, numArg, useNumberSamples, useRowRename } from "./parts";
import { RunHeader, RunLine, ToggleLegend, runTitle } from "./RunList";
import { LiftSheetRows, QuickRunsRows, sheetShows } from "./QuickRunsControls";
import { RunPropRows } from "./RunPropControls";
import { SeasonDates } from "./SeasonDates";
import { liftsOf, runsOf } from "./resortData";
import styles from "./hub.module.scss";

/** A run row's rename id. */
const runId = (row: RunRow): string => entityId(row.entity);
const NO_JOINS = { top: null, bottom: null, refused: null };

export function RunsView({ listRef }: { listRef: RefObject<HTMLDivElement> }): JSX.Element {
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
  const reshape = useValue(reshapeRun$);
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
    focused$.update({ kind: "run", entity: row.entity, top: NULL_ENTITY });
    hubTriggers.focusRun(row.entity);
  }, []);

  const rows = useMemo(() => trailListOrder(runsOf(runs, selected)), [runs, selected]);   // Numbered trails by number, the cat tracks last
  const firstTrack = rows.findIndex(isCatTrackRow);   // their group's heading stands above it: the trail counts leave them out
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

  // One context area above the list: the Quick runs rows and the picked run's rows (the draw rows and the tree
  // rows live in the build dock). The area shows nothing (and no divider) when idle.
  const focusedRow = focusedId ? rows.find((r) => r.entity && entityId(r.entity) === focusedId) : undefined;
  const reshaping = !!focusedRow && draw.active && sameEntity(reshape, focusedRow.entity);
  const parkWhy = focusedRow ? parkUncounted(focusedRow, liveMap.get(focusedId)?.openState) : null;
  // The picked trail's detail opens with its stats (RunList TrailStats): its live row, the lift that serves it, snow gating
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
  const toolRows = quick?.active ? <QuickRunsRows />
    : focusedRow ? <RunPropRows key={focusedId} row={focusedRow} editing={reshaping} draw={draw} parkWhy={parkWhy} live={focusedLive} liftName={focusedLift} gating={gating} night={nightOf(focusedRow)} closedSeason={closedSeason} joins={joins} />
    : null;
  // The plan sheet's lifts stay with the planner closed, above whatever else the area holds (the open planner draws them itself).
  const contextRows = !quick?.active && sheetShows(quick) ? (toolRows ? <><LiftSheetRows /><Divider />{toolRows}</> : <LiftSheetRows />) : toolRows;
  const context = contextRows && <>{contextRows}<Divider /></>;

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
      {context}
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
          {rows.map((row, i) => {
            const id = row.entity ? entityId(row.entity) : `row-${i}`;
            return (
              <Fragment key={id}>
              {i === firstTrack && <div className={styles.dimLine}><LocText entry={HUB_FMT.mountainCatTracks} args={{ N: numArg(rows.length - i, Unit.Integer) }} /></div>}
              <RunLine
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
              />
              </Fragment>
            );
          })}
        </div>
      )}
    </>
  );
}
