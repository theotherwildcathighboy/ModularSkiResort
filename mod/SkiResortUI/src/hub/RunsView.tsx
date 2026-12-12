/*
 * src/hub/RunsView.tsx - the Runs view: one context area, the piste-map toggle and the run list of the shown ski area.
 * The context area holds the Quick runs or picked run's rows. It is empty when idle. While the game's Snow visuals option is
 * off (CityStats.snowVisualsOff), one note sits above the list: the runs then draw almost no snow, and the player cannot tell that they still work.
 * The Resort Planner's plan sheet (its
 * proposed lifts and their build state) stays at the top while the planner is closed and the sheet has rows.
 * One list, no pager (this view and Lifts are the two that may scroll).
 * The piste-map check box shows C#'s value (pisteMap$), never a guess: a click sends setPisteMap(!value), and C# answers by pushing it.
 * RunLine sends hoverRun on enter (dedup). Leaving the list and unmounting send Null once (HubPanel covers the area switch and the panel unmount).
 * Joins: runLive by entityId (hubRules.runLiveMap), lift names by LiftRow.entity. The code memoizes both, so a live push re-renders only the
 * rows that moved. Panel file: subscribes selectedResort$, runs$, runLive$, resortLive$, lifts$, pisteMap$, city$, quickRuns$ and drawRun$, and the
 * locals focused$ and reshapeRun$. While the trail tool is on for the picked trail's Edit, the area keeps that trail's rows.
 * The prop rows (RunPropRows) act on the focused run: a click on its row picks it.
 */
import { useCallback, useEffect, useMemo } from "react";
import type { RefObject } from "react";
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { NULL_ENTITY, city$, drawRun$, entityId, sameEntity, hubTriggers, lifts$, pisteMap$, quickRuns$, resortLive$, runLive$, runs$, selectedResort$ } from "../bindings";
import type { RunRow } from "../bindings";
import { useT } from "../l10n";
import { liveOf, parkUncounted, runLiveMap, todaySummer, trailListOrder } from "./hubRules";
import { focused$, reshapeRun$, sendHoverRun } from "./hubState";
import { HUB_LOC } from "./hubText";
import { CheckBox, Divider, Tip, cx, useFalling, useNumberSamples, useRowRename } from "./parts";
import { RunHeader, RunLine, ToggleLegend } from "./RunList";
import { LiftSheetRows, QuickRunsRows, sheetShows } from "./QuickRunsControls";
import { RunPropRows } from "./RunPropControls";
import { runsOf } from "./resortData";
import styles from "./hub.module.scss";

/** A run row's rename id. */
const runId = (row: RunRow): string => entityId(row.entity);

export function RunsView({ listRef }: { listRef: RefObject<HTMLDivElement> }): JSX.Element {
  const t = useT();
  const samples = useNumberSamples();
  const selected = useValue(selectedResort$);
  const runs = useValue(runs$);
  const runLive = useValue(runLive$);
  const lifts = useValue(lifts$);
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

  // The trail tool closed (on -> off): no trail edit any more. A refused launch leaves it set until the next pick.
  useFalling(draw.active, () => reshapeRun$.update(NULL_ENTITY));

  const onPick = useCallback((row: RunRow) => {
    reshapeRun$.update(NULL_ENTITY);
    focused$.update({ kind: "run", entity: row.entity, top: NULL_ENTITY });
    hubTriggers.focusRun(row.entity);
  }, []);

  const rows = useMemo(() => trailListOrder(runsOf(runs, selected)), [runs, selected]);   // Numbered trails by number
  const areaLive = useValue(resortLive$);
  const offSeason = todaySummer(liveOf(areaLive, selected));   // On toggles read on-but-idle off-season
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
  const toolRows = quick?.active ? <QuickRunsRows />
    : focusedRow ? <RunPropRows key={focusedId} row={focusedRow} editing={reshaping} draw={draw} parkWhy={parkWhy} live={focusedLive} liftName={focusedLift} gating={gating} />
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
              <RunLine
                key={id}
                row={row}
                live={liveMap.get(id)}
                liftName={row.served ? liftNames.get(entityId(row.servedBy)) : undefined}
                t={t}
                samples={samples}
                focused={id === focusedId}
                renaming={id === renaming}
                gating={gating}
                offSeason={offSeason}
                onPick={onPick}
                onPen={onPen}
                onRename={onRename}
                onRenameClose={onRenameClose}
              />
            );
          })}
        </div>
      )}
    </>
  );
}
