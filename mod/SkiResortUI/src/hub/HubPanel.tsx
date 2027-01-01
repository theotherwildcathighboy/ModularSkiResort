/*
 * src/hub/HubPanel.tsx - the Ski Resort hub panel: frame, link states, layout.
 * HubRoot mounts this only while the hub is open. So every useValue() below unsubscribes on close, and C# stops computing panel data.
 * Link states (useHubConnection): absent = a "not connected" notice; mismatch = plain title and core bindings only (C# never gates
 * triggers on the contract); ok = switcher, status block, tiles, view, BuildStrip footer.
 * OkPanel subscribes only the slow bindings. Leaf components subscribe the live ones.
 * The panel has a FIXED height (.panelFixed), and the Scrollable's gutter is zero: see the note.
 * Engine notes: EngineNotes/HubPanel.tsx.md
 */
import { useEffect, useRef } from "react";
import { useValue } from "cs2/api";
import { Panel } from "cs2/ui";
import { HUB_CONTRACT, NULL_ENTITY, build$, convert$, hubMotion$, isNullEntity, liftLine$, lifts$, operations$, pisteMap$, quickRuns$, resorts$, runReplaced$, runs$, sameEntity, selectedResort$, toolFacts$ } from "../bindings";
import type { Entity } from "cs2/utils";
import { LOC, useT } from "../l10n";
import { BuildStrip, MISMATCH_FOOTER, OkFooter } from "./BuildStrip";
import { ConvertCard, ConvertLine, convertDue, convertLineShown } from "./ConvertCard";
import { OperationsNotice } from "./Operations";
import { operationsAreaOf, operationsReady } from "./buildingRules";
import { ErrorBoundary } from "./ErrorBoundary";
import { GuestsView } from "./GuestsView";
import { HistoryView } from "./HistoryView";
import { SeasonView } from "./SeasonView";
import { AttractionView } from "./AttractionView";
import { AreaList } from "./AreaList";
import { HubHeader } from "./HubHeader";
import { BuildingsView } from "./BuildingsView";
import { NO_FOCUS, areaListOpen$, cardOff$, focused$, footerShape$, folds$, historyToday$, openFold, problemsOpen$, resetHoverRun, reshapeRun$, runToolSeen, sendHoverRun, syncCardOpen$, toolOn$, useHubConnection, view$ } from "./hubState";
import { FitContext, Pager, useViewPager } from "./fit";
import type { HubConnection } from "./hubState";
import { HUB_FMT, HUB_LOC } from "./hubText";
import { useLayoutReport } from "./layoutReport";
import { LiftsView } from "./LiftsView";
import { MoneyView } from "./MoneyView";
import { OverviewPage } from "./OverviewPage";
import { LocText, cx } from "./parts";
import { usePanelDrag } from "./panelDrag";
import { RunsView } from "./RunsView";
import { StartCard } from "./StartCard";
import { hubClosed } from "./seenRules";
import { playEvent } from "./sounds";
import { StatusBlock } from "./StatusBlock";
import { ToolCard } from "./ToolCard";
import { HubEscape, TrailMapPanel } from "./TrailMap";
import { TreesFoldout } from "./TreeControls";
import { ViewTiles } from "./ViewTiles";
import { activeToolKey, toolTabFollow } from "./hubRules";
import { currentResort, liftsOf, resortEntries, runsOf } from "./resortData";
import styles from "./hub.module.scss";

export interface HubPanelProps {
  onClose: () => void;
}

/** Right side, clear of the game's own buttons: the two at the top right and the column at the right edge */
export const HUB_PANEL_INITIAL_POSITION = { x: 0.965, y: 0.23 };

/** The backdrop of the two overlays (area list, problems popover): a click anywhere else in the content closes them */
function OverlayBackdrop(): JSX.Element | null {
  const areas = useValue(areaListOpen$);
  const probs = useValue(problemsOpen$);
  if (!areas && !probs) return null;
  return (
    <div className={styles.overlayBackdrop} onClick={() => { areaListOpen$.update(false); problemsOpen$.update(false); }} />
  );
}

/** The active tool CHANGING to a run tool (run drawing, cat track, Quick runs) selects the Runs view. A change to a lift tool (a lift
 *  line item, the lift tool) selects the Lifts view, where its info shows (hubRules.toolTabFollow). The same tool staying active
 *  selects nothing. While the lift build queue runs, the lift tool the queue opens selects nothing (the lift block is in the Runs view). This component renders nothing. It subscribes only here, so the panel body does not re-render on build updates. */
function RunsTabFollow(): null {
  const items = useValue(build$);
  const quick = useValue(quickRuns$);
  const lift = useValue(liftLine$);
  const key = activeToolKey(items, quick?.active, lift?.active);
  const hold = quick?.sheet?.running === true;
  useEffect(() => {
    const step = toolTabFollow(runToolSeen.value, key, hold);
    runToolSeen.value = step.seen;
    if (step.select && view$.value !== step.select) view$.update(step.select);
  }, [key, hold]);
  useEffect(() => () => { runToolSeen.value = ""; }, []);
  return null;
}

/** One sound when the drawn trails are built (ToolFacts.built rises). It hears the first number only. Renders nothing. */
function BuiltSound(): null {
  const built = useValue(toolFacts$).built;
  const heard = useRef(built);
  useEffect(() => {
    if (built > heard.current) playEvent("trailBuilt");
    heard.current = built;
  }, [built]);
  return null;
}

function OkPanel({ onClose, stampNote }: HubPanelProps & { stampNote: string | null }): JSX.Element {
  const t = useT();
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const runs = useValue(runs$);
  const lifts = useValue(lifts$);
  const view = useValue(view$);
  const dayFirst = useValue(historyToday$);
  // Old runs wait for the conversion choice. The open card takes the place of the body, a closed one leaves a line
  const convert = useValue(convert$);
  const operations = useValue(operations$);
  const due = convertDue(convert);
  const convertShown = due && convert.open;
  const pisteMap = useValue(pisteMap$);   // the convert card's map legend names what the map draws (planned trails when it is on)
  const headerRef = useRef<HTMLDivElement>(null);
  const contentRef = useRef<HTMLDivElement>(null);
  const footerRef = useRef<HTMLDivElement>(null);
  const listRef = useRef<HTMLDivElement>(null);
  const probeRef = useRef<HTMLDivElement>(null);
  const statusRef = useRef<HTMLDivElement>(null);
  const problemsRef = useRef<HTMLDivElement>(null);
  const tilesRef = useRef<HTMLDivElement>(null);
  const viewRef = useRef<HTMLDivElement>(null);
  // A new page slides in. Two classes with the same keyframes take turns, because a class that stays does not run again
  const motion = useValue(hubMotion$);
  const turn = useRef({ view, n: 0 });
  if (turn.current.view !== view) turn.current = { view, n: turn.current.n + 1 };

  const entries = resortEntries(resorts);
  const hasSign = entries.signs.length > 0;
  const cur = currentResort(entries, selected);
  const shownSign = cur.row && !cur.isUnlinked ? cur.row.sign : NULL_ENTITY;
  // The season's notice stands in the views it is about, not in an area that has a shed and a pump house. The Guests, Finances and History
  // pages need the whole height.
  const noticeShown = operations.notice && resorts.some((r) => !sameEntity(r.sign, NULL_ENTITY)) && !convertShown && !convertLineShown(convert)
    && (view === "overview" || view === "runs" || view === "buildings") && !operationsReady(operationsAreaOf(operations, shownSign));
  // A tool runs: the panel is a small card, so the mountain is free. The views stay mounted (display none), so the picked trail and lift, the
  // page and the folds are as they were when the tool ends. The header's area list needs the room of the full panel.
  const tool = useValue(toolOn$);
  const cardOff = useValue(cardOff$);
  const areasOpen = useValue(areaListOpen$);
  // Edit of a built trail keeps the full panel: the trail's own rows stand there.
  const editing = !isNullEntity(useValue(reshapeRun$));
  // A city without a sign shows the card too: a new player may start with the planner, a trail or a lift, and their facts stand only in the card.
  const facts = tool === "planner" || tool === "trail" || tool === "catTrack" || tool === "liftLine";
  const cardMay = (hasSign || facts) && !convertShown && !editing;
  const card = cardMay && tool !== "" && !cardOff && !areasOpen;
  usePanelDrag(headerRef, card);
  const fixed = hasSign || (runs?.length ?? 0) > 0 || (lifts?.length ?? 0) > 0;
  const rows = view === "runs" ? runsOf(runs, shownSign).length : view === "lifts" ? liftsOf(lifts, shownSign).length : 0;
  useLayoutReport({
    header: headerRef, content: contentRef, footer: footerRef, list: listRef, probe: probeRef,
    status: statusRef, problems: problemsRef, tiles: tilesRef, view: viewRef,
  }, rows, view);

  // Panel mount: forget the last hover (no send). Panel unmount: clear it in C#
  useEffect(() => {
    playEvent("hubOpen");
    resetHoverRun();
    areaListOpen$.update(false);
    problemsOpen$.update(false);
    return () => {
      sendHoverRun(NULL_ENTITY);
      playEvent("hubClose");
      hubClosed();
    };
  }, []);

  // Area switch: keep the view, drop a focused row of the old area, clear the hover
  const areaKey = `${shownSign.index}:${shownSign.version}:${cur.isUnlinked ? 1 : 0}`;
  useEffect(() => {
    const f = focused$.value;
    if (f.kind !== "none") {
      // A run or lift its list does not hold yet stays picked (a world pick opens the hub before the list is pushed)
      const isLift = (l: { entity: Entity; top: Entity }): boolean => sameEntity(l.entity, f.entity) && sameEntity(l.top, f.top);
      const still = f.kind === "run"
        ? runsOf(runs, shownSign).some((r) => sameEntity(r.entity, f.entity)) || !(runs ?? []).some((r) => sameEntity(r.entity, f.entity))
        : liftsOf(lifts, shownSign).some(isLift) || !(lifts ?? []).some(isLift);
      if (!still) focused$.update(NO_FOCUS);
    }
    sendHoverRun(NULL_ENTITY);
    problemsOpen$.update(false);   // the popover lists the old area's rows
    syncCardOpen$.update(false);   // the Sync card lists one area
  }, [areaKey]);

  // A re-emitted run (Groomed toggled: a new entity): the focus follows it
  const replaced = useValue(runReplaced$);
  useEffect(() => {
    const f = focused$.value;
    if (f.kind === "run" && sameEntity(f.entity, replaced.from)) focused$.update({ kind: "run", entity: replaced.to, top: NULL_ENTITY });
  }, [replaced.seq]);

  // The view pager (fit.tsx): a view still taller than the box after its folds shows its rows page by page. Runs and Lifts
  // list every row and may scroll. A view switch, a fold toggle or an area switch returns to page 1.
  const folds = useValue(folds$);
  // The footer opens and closes like the game's toolbar (BuildStrip). A new footer shape re-renders the panel. So the pager re-fits
  // at once (its layout effect), not on its next poll (a 400 ms scrollbar flash). The pager also drops the room it measured for
  // the other footer.
  const footerShape = useValue(footerShape$);
  // The expanded "+N more problems" list is in the flow (StatusBlock .problemList): opening or closing it changes the view's room
  const problemsListOpen = useValue(problemsOpen$);
  // A fold toggle within the view (not a view switch) bumps foldSeq: the pager then shows the page holding that fold's header
  const fold = view === "buildings" ? [view, "bldFamilies", "bldFamiliesMany"].map((v) => openFold(folds, v)).join("|") : openFold(folds, view);   // the families have folds of their own
  const foldSeen = useRef({ view, fold, seq: 0 });
  if (foldSeen.current.view !== view) foldSeen.current = { view, fold, seq: foldSeen.current.seq };
  else if (foldSeen.current.fold !== fold) foldSeen.current = { view, fold, seq: foldSeen.current.seq + 1 };
  // The Today card is the History view's first page (HistoryView); its end is a page break (styles.pageBreak, fit.tsx breakClass)
  const viewPager = useViewPager(viewRef, contentRef, hasSign && !convertShown && !card && view !== "runs" && view !== "lifts",
    `${view}|${fold}|${areaKey}|${dayFirst ? "day" : ""}`, styles.foldRow, `${footerShape}|${problemsListOpen ? "p" : ""}`, styles.foldRowLast, foldSeen.current.seq, styles.pagerKeepTail,
    [], [], styles.divider, `${view}|${areaKey}|${card ? "card" : ""}|${dayFirst ? "day" : ""}`, styles.pageBreak, styles.infoHeader, styles.pagePart, styles.pagerHold);

  // Plain markup only: an error-boundary fallback must not be able to throw
  const title = t(LOC.title);
  const failed = <div className={styles.sectionFailed}>{t(HUB_LOC.sectionFailed)}</div>;

  let body: JSX.Element;
  if (convertShown) {
    body = (
      <ErrorBoundary where="panel.convert" fallback={failed}>
        <ConvertCard state={convert} pisteMap={pisteMap} />
      </ErrorBoundary>
    );
  } else if (!hasSign) {
    body = (
      <ErrorBoundary where="panel.start" fallback={failed}>
        <StartCard />
      </ErrorBoundary>
    );
  } else {
    let shownView: JSX.Element;
    switch (view) {
      case "runs": shownView = <RunsView listRef={listRef} shown={!card} />; break;
      case "lifts": shownView = <LiftsView listRef={listRef} shown={!card} />; break;
      case "buildings": shownView = <BuildingsView />; break;
      case "guests": shownView = <GuestsView />; break;
      case "money": shownView = <MoneyView />; break;
      case "history": shownView = <HistoryView />; break;
      case "season": shownView = <SeasonView />; break;
      case "attraction": shownView = <AttractionView />; break;
      case "news": shownView = <OverviewPage news />; break;
      default: shownView = <OverviewPage />; break;
    }
    body = (
      <>
        <ErrorBoundary where="panel.status" fallback={failed}>
          <StatusBlock statusRef={statusRef} problemsRef={problemsRef} card={card} />
        </ErrorBoundary>
        <ErrorBoundary where="panel.tiles" fallback={failed}>
          <ViewTiles tilesRef={tilesRef} />
        </ErrorBoundary>
        <div ref={viewRef} className={cx(styles.viewSlot, motion && turn.current.n > 0 && (turn.current.n % 2 ? styles.pageInA : styles.pageInB))}>
          <ErrorBoundary key={view} where={`panel.${view}`} fallback={failed}>
            {shownView}
          </ErrorBoundary>
        </div>
      </>
    );
  }

  // the trail map is a second panel beside this one (it exists only while the hub is open), and Esc closes it first (483)
  return (
    <>
    <Panel
      draggable
      header={
        <div ref={headerRef} className={styles.headerSlot}>
          <div ref={probeRef} className={styles.remProbe} />
          <ErrorBoundary where="panel.header" fallback={<span className={styles.plainTitle}>{title}</span>}>
            <HubHeader />
          </ErrorBoundary>
        </div>
      }
      footer={
        <div ref={footerRef} className={styles.footerSlot}>
          {/* the pager at the top of the footer, over the tab row: its corners are where reading a page ends */}
          {hasSign && !convertShown && !card && viewPager.pages > 1 && <Pager fit={viewPager} />}
          <ErrorBoundary where="panel.build" fallback={failed}>
            {/* the conversion card shows the Trails family (the old runs become trails), never the remembered Safety tab */}
            <OkFooter family={convertShown ? "trails" : undefined} cardMay={cardMay} />
          </ErrorBoundary>
        </div>
      }
      onClose={onClose}
      initialPosition={HUB_PANEL_INITIAL_POSITION}
      className={cx(styles.panel, motion && styles.motion, (fixed || card) && styles.panelFixed, card && styles.panelCard)}
      contentClassName={cx(styles.panelContent, card && styles.panelContentCard)}
    >
      <FitContext.Provider value={contentRef}>
        {card && (
          <ErrorBoundary where="panel.toolCard" fallback={failed}>
            <ToolCard tool={tool} />
          </ErrorBoundary>
        )}
        {/* the two views that scroll as a whole keep a right gutter for the bar (it draws over the content, no gutter of its own) */}
        <div ref={contentRef} className={cx(styles.body, styles.bodyAnchor, card && styles.bodyHidden, hasSign && !convertShown && (view === "runs" || view === "lifts") && styles.bodyScrolls)}>
          {convertLineShown(convert) && (
            <ErrorBoundary where="panel.convertLine" fallback={failed}>
              <ConvertLine state={convert} />
            </ErrorBoundary>
          )}
          {noticeShown && (
            <ErrorBoundary where="panel.operationsNotice" fallback={null}>
              <OperationsNotice state={operations} />
            </ErrorBoundary>
          )}
          {body}
          {stampNote && <div className={styles.stampNote}>{stampNote}</div>}
          <OverlayBackdrop />
          <RunsTabFollow />
          <BuiltSound />
          <ErrorBoundary where="panel.areas" fallback={failed}>
            <AreaList />
          </ErrorBoundary>
        </div>
      </FitContext.Provider>
    </Panel>
    <ErrorBoundary where="panel.trailMap" fallback={null}>
      <TrailMapPanel />
    </ErrorBoundary>
    <ErrorBoundary where="panel.escape" fallback={null}>
      <HubEscape onCloseHub={onClose} />
    </ErrorBoundary>
    </>
  );
}

/** No contract number from C# (0) or a mismatch: core only */
function LinkPanel({ onClose, c }: HubPanelProps & { c: HubConnection }): JSX.Element {
  const t = useT();
  const failed = <div className={styles.sectionFailed}>{t(HUB_LOC.sectionFailed)}</div>;
  if (c.state === "absent") {
    return (
      <Panel
        draggable
        header={t(LOC.title)}
        onClose={onClose}
        initialPosition={HUB_PANEL_INITIAL_POSITION}
        className={styles.panel}
        contentClassName={styles.panelContent}
      >
        <div className={styles.notice}>{t(LOC.notConnected)}</div>
      </Panel>
    );
  }
  return (
    <Panel
      draggable
      header={t(LOC.title)}
      footer={
        <div className={styles.footerSlot}>
          <ErrorBoundary where="panel.build" fallback={failed}>
            <BuildStrip info={MISMATCH_FOOTER} />
          </ErrorBoundary>
        </div>
      }
      onClose={onClose}
      initialPosition={HUB_PANEL_INITIAL_POSITION}
      className={styles.panel}
      contentClassName={styles.panelContent}
    >
      <div className={styles.body}>
        <div className={styles.notice}>
          <LocText entry={HUB_FMT.contractMismatchCore} args={{ UI: String(HUB_CONTRACT), DLL: String(c.dllContract) }} />
        </div>
        <ErrorBoundary where="panel.trees" fallback={failed}>
          <TreesFoldout />
        </ErrorBoundary>
      </div>
    </Panel>
  );
}

export function HubPanel({ onClose }: HubPanelProps): JSX.Element {
  const t = useT();
  const c = useHubConnection();
  if (c.state !== "ok") return <LinkPanel onClose={onClose} c={c} />;
  const stampNote = !c.stampMatches && !c.standaloneBundle ? t(LOC.stampDiffers) : null;
  return <OkPanel onClose={onClose} stampNote={stampNote} />;
}
