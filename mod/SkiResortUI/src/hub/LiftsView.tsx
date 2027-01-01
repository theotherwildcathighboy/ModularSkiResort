/*
 * src/hub/LiftsView.tsx - the Lifts view: the shown area's lifts (LiftLine2 rows, LiftTable.tsx) and two always-shown totals.
 * React key = liftId (entity/top) plus "#n" for a repeat: two unfinished lines from one station are two census rows with one key.
 * The lifts of a gondola with a mid station stand together (hubRules.liftGroups), with one line between them that says so.
 * One list, no pager: this view and the Runs view may scroll.
 * Panel file (gate R11): subscribes resorts$, selectedResort$, resortLive$ (summer), lifts$, liftRiders$, problems$ (each lift's
 * geometry facts), skiDay$ (rides today pick the clock word), resortStars$ and liftLine$.
 * editLift$ remembers which lift's Edit opened the lift tool, so only that Edit is lit; the tool closing by any path clears it.
 * Engine notes: EngineNotes/LiftsView.tsx.md
 */
import { Fragment, useCallback, useEffect, useMemo, useRef } from "react";
import type { RefObject } from "react";
import { useValue } from "cs2/api";
import { Unit } from "cs2/l10n";
import { LIFT_FEED, LIFT_STATUS, NULL_ENTITY, STAR_PART, entityId, hubTriggers, liftLine$, liftRiders$, lifts$, problems$, resortLive$, resortStars$, resorts$, selectedResort$, skiDay$ } from "../bindings";
import type { LiftRiderCount, LiftRidersState, LiftRow, ProblemRow } from "../bindings";
import { useT } from "../l10n";
import {
  LIFTS_FOLDED_FROM, liftFactsOf, liftKey, liftSections, liftRowShown, liftTypesOf, liftLineRowShown, liveOf, loneStations, partnerPlaced, pickFolds, rodeToday,
  LIFTS_OPEN_MIN, seasonDone, skiDayOf, summerPairCost, todaySummer,
} from "./hubRules";
import { CardRow, useOpenCard } from "./CardRow";
import { Fold } from "./fit";
import { NO_FOCUS, editLift$, focused$, showFold } from "./hubState";
import { HUB_LOC, LIFT_ROW_DEBRIS, LIFT_ROW_STORM, LIFT_STATUS_TEXT, LIFT_TYPE } from "./hubText";
import { CapacityLine, LiftLine2, liftId } from "./LiftTable";
import type { LiftInfo } from "./LiftTable";
import { LiftDetail } from "./LiftRiders";
import type { LiftEdit } from "./LiftRiders";
import { Divider, Num, cx, useFalling, useRowRename } from "./parts";
import { LiftSheetAside } from "./QuickRunsControls";
import { currentResort, liftsOf, resortEntries } from "./resortData";
import { starGain, starsOf } from "./starRules";
import styles from "./hub.module.scss";

/** A rider count's value by base station (entityId), for the counts whose value is not 0. */
function byBase(riders: LiftRidersState | null | undefined, pick: (c: LiftRiderCount) => number): Map<string, number> {
  const m = new Map<string, number>();
  if (riders && riders.ready) {
    for (const c of riders.lifts ?? []) {
      const v = c ? pick(c) : 0;
      if (v !== 0) m.set(entityId(c.entity), v);
    }
  }
  return m;
}

/** `shown`: false while the small card of a tool hides the page. */
export function LiftsView({ listRef, shown }: { listRef: RefObject<HTMLDivElement>; shown: boolean }): JSX.Element {
  const t = useT();
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const liftRows = useValue(lifts$);
  const focused = useValue(focused$);
  const riders = useValue(liftRiders$);
  const liftTool = useValue(liftLine$);
  const editing = useValue(editLift$);
  const problems = useValue(problems$);
  const day = useValue(skiDay$);
  const starRows = useValue(resortStars$);
  const live = useValue(resortLive$);   // summer (a tram reads "sightseeing")
  const { renaming, onPen, onRename, onRenameClose } = useRowRename(liftId);

  // The status words plus Storm / Debris (hubRules.liftRowShown): the word cell's StableWidth samples, so a row never changes width
  const words = useMemo(() => [...LIFT_STATUS_TEXT, LIFT_ROW_STORM, LIFT_ROW_DEBRIS, HUB_LOC.liftServiceClosing].map((e) => t(e)), [t]);
  // why each lift takes no riders now (LiftRiderCount.closedWhy), by base station: a Running row reads closed
  const whyOf = useMemo(() => byBase(riders, (c) => (c.closedWhy > 0 ? c.closedWhy : 0)), [riders]);
  // when avalanche control lets a waiting lift open (LiftRiderCount.opensMin), by base station
  const opensOf = useMemo(() => byBase(riders, (c) => (c.opensMin > 0 ? c.opensMin : 0)), [riders]);
  // why a lift gets no riders (LiftRiderCount.feed), by base station; only the two "no riders" reasons are kept
  const feedOf = useMemo(() => byBase(riders, (c) => (c.feed === LIFT_FEED.NoWayIn || c.feed === LIFT_FEED.OnlyFromUnfed ? c.feed : 0)), [riders]);
  // the service of each base station's lift (LiftRiderCount.service): a closed lift with riders aboard reads Closing (hubRules.liftRowClosing)
  const serviceOf = useMemo(() => byBase(riders, (c) => c.service | 0), [riders]);
  // the people in line at each base station (LiftRiderCount.line: in line, held ones included)
  const lineOf = useMemo(() => byBase(riders, (c) => (c.line > 0 ? c.line : 0)), [riders]);
  // the rows that name their line now (hubRules.liftLineRowShown: on over 8 minutes of loading, off at 6): the last answer is kept per base station
  const lineShown = useRef<Set<string>>(new Set());
  // StableWidth samples for the type words: every known type, so a row's cell never changes width
  const allTypeWords = useMemo(() => Object.keys(LIFT_TYPE).map((k) => t(LIFT_TYPE[k])), [t]);
  const onPick = useCallback((row: LiftRow) => {
    const f = focused$.value;
    if (pickFolds(f.kind === "lift" ? liftKey(f.entity, f.top) : "", liftId(row))) {
      focused$.update(NO_FOCUS);   // a second click on the open row folds it
      return;
    }
    focused$.update({ kind: "lift", entity: row.entity, top: row.top });
    hubTriggers.focusLift(row.entity, row.top);
  }, []);
  // the tool closed (on -> off) by any path: no lift's Edit is lit any more
  useFalling(liftTool.active, () => editLift$.update(""));

  const row = currentResort(resortEntries(resorts), selected).row;
  const lifts = liftsOf(liftRows, selected);
  // A lift closed for the night reads "Last ride" after rides today, else "Opens" (the ledger day rolls at 05:00)
  const rode = rodeToday(skiDayOf(day, selected));
  const summer = todaySummer(liveOf(live, selected));
  const liveNow = liveOf(live, selected);
  const done = seasonDone(liveNow);
  const areaNight = !!liveNow && liveNow.outOfHours === true && !done;
  // The lifts' geometry facts by row name (stable between renders while problems$ holds still, so the rows' memo holds)
  const factsByName = useMemo(() => {
    const m = new Map<string, ProblemRow[]>();
    for (const l of lifts) if (l && l.name && !m.has(l.name)) {
      const f = liftFactsOf(problems, selected, l.name);
      if (f.length > 0) m.set(l.name, f);
    }
    return m;
  }, [problems, liftRows, selected]);
  // each running lift's people in line while the line is long (0 = not shown). A lift that takes no riders shows none.
  const lineNOf = new Map<string, number>();
  const shownBefore = lineShown.current;
  const shownNow = new Set<string>();
  for (const l of lifts) {
    if (!l || !l.hasBase) continue;
    const id = entityId(l.entity);
    const running = liftRowShown(l.status, whyOf.get(id) ?? 0).status === LIFT_STATUS.Running && l.capacityPerHour >= 0;
    const n = running ? lineOf.get(id) ?? 0 : 0;
    if (liftLineRowShown(shownBefore.has(id), n, l.capacityPerHour)) {
      shownNow.add(id);
      lineNOf.set(id, n);
    }
  }
  lineShown.current = shownNow;
  // Lone stations pair across rows (the census never puts both on one row)
  const lone = loneStations(lifts);
  const typeWords = liftTypesOf(lifts).length >= 2 ? allTypeWords : null;
  const focusedId = focused.kind === "lift" ? liftKey(focused.entity, focused.top) : "";
  const keyCount = new Map<string, number>();
  // The picked lift of this area (a row with a base station lists riders)
  const focusedRow = focusedId ? lifts.find((l) => liftId(l) === focusedId) : undefined;
  const openKey = focusedRow && focusedRow.hasBase ? entityId(focusedRow.entity) : "";
  useEffect(() => {
    hubTriggers.ridersOpen(focusedRow && focusedRow.hasBase ? focusedRow.entity : NULL_ENTITY);
    // keyed on the base station, not on the row object (a stats push renews it)
  }, [openKey]);
  useEffect(() => () => {
    hubTriggers.ridersOpen(NULL_ENTITY);
    if (focused$.value.kind === "lift") focused$.update(NO_FOCUS);   // a view switch folds the picked lift
  }, []);
  // the picked lift's Edit, lit while the tool is on from it; a lit one closes the tool
  const editOn = !!focusedRow && liftTool.active && editing === focusedId;
  const edit: LiftEdit | null = focusedRow ? {
    on: editOn,
    onSelect: () => {
      if (editOn) {
        editLift$.update("");
        hubTriggers.liftLineToggle();
      } else {
        editLift$.update(focusedId);
        hubTriggers.editLift(focusedRow.entity, focusedRow.top);
      }
    },
  } : null;
  const infoOf = (l: LiftRow): LiftInfo => {
    const id = l.hasBase ? entityId(l.entity) : "";
    return {
      partner: partnerPlaced(l, lone), why: whyOf.get(id) ?? 0, opensMin: opensOf.get(id) ?? -1, feed: feedOf.get(id) ?? 0, service: serviceOf.get(id) ?? 0,
      summer, rodeToday: rode, areaNight, seasonDone: done, areaOpen: !!liveNow && !liveNow.summer, unlitOpenMin: liveNow ? liveNow.unlitOpenMin : LIFTS_OPEN_MIN, facts: factsByName.get(l.name),
    };
  };
  const detail = focusedRow && edit
    ? <LiftDetail key={focusedId} row={focusedRow} riders={riders} info={infoOf(focusedRow)} edit={edit} pairCost={summerPairCost(focusedRow, lifts)} gain={starGain(starsOf(starRows, selected), STAR_PART.Lift)} /> : null;

  const sections = liftSections(lifts);
  const foldView = lifts.filter((l) => l && l.status !== LIFT_STATUS.Unfinished).length >= LIFTS_FOLDED_FROM ? "liftsMany" : "lifts";
  const isOpen = (l: LiftRow): boolean => liftRowShown(l.status, l.hasBase ? whyOf.get(entityId(l.entity)) ?? 0 : 0).status === LIFT_STATUS.Running;
  // A picked lift always shows its row: its part of the list opens
  const focusedPart = focusedId ? sections.find((s) => s.groups.some((g) => g.some((l) => liftId(l) === focusedId)))?.id ?? "" : "";
  useEffect(() => { if (focusedPart !== "") showFold(foldView, focusedPart); }, [focused, focusedPart, foldView]);
  const keyed = (l: LiftRow): { l: LiftRow; id: string; seen: number } => {
    const id = liftId(l), seen = keyCount.get(id) ?? 0;
    keyCount.set(id, seen + 1);
    return { l, id, seen };
  };

  useOpenCard(listRef, detail ? focusedId : "", focused, focusedPart, shown);
  const rowOf = ({ l, id, seen }: { l: LiftRow; id: string; seen: number }, rowTypes: string[] | null): JSX.Element => {
    const line = (
      <LiftLine2
        row={l}
        {...infoOf(l)}
        t={t}
        words={words}
        typeWords={rowTypes}
        lineN={l.hasBase ? lineNOf.get(entityId(l.entity)) ?? 0 : 0}
        focused={id === focusedId}
        renaming={seen === 0 && id === renaming}
        onPick={onPick}
        onPen={onPen}
        onRename={onRename}
        onRenameClose={onRenameClose}
      />
    );
    return <CardRow key={seen === 0 ? id : `${id}#${seen}`} id={id} row={line}>{seen === 0 && id === focusedId && detail}</CardRow>;
  };

  return (
    <>
      <LiftSheetAside />
      {lifts.length === 0 ? (
        <div className={styles.dimLine}>{t(HUB_LOC.liftsEmpty)}</div>
      ) : (
        <div ref={listRef} className={cx(styles.list, styles.listAll)}>
          {sections.map((s) => {
            const byType = s.id !== "" && s.id !== "unfinished", types = byType ? null : typeWords;   // the heading names the type
            const body = s.groups.map((group) => {
              if (group.length < 2) return rowOf(keyed(group[0]), types);
              return (
                <div key={`mid ${liftId(group[0])}`} className={styles.liftPair}>
                  {group.map((l, i) => (
                    <Fragment key={i}>
                      {i > 0 && <div className={styles.liftPairMid}>{t(HUB_LOC.liftMidStation)}</div>}
                      {rowOf(keyed(l), types)}
                    </Fragment>
                  ))}
                  <div className={styles.liftPairBar} />
                </div>
              );
            });
            if (s.id === "") return <Fragment key="all">{body}</Fragment>;
                        return (
              <Fold key={s.id} view={foldView} id={s.id} header label={!byType ? t(LIFT_STATUS_TEXT[LIFT_STATUS.Unfinished]) : LIFT_TYPE[s.id] ? t(LIFT_TYPE[s.id]) : s.id}
                value={!byType ? String(s.lifts) : `${s.groups.reduce((n, g) => n + g.filter(isOpen).length, 0)} / ${s.lifts}`}>
                {body}
              </Fold>
            );
          })}
        </div>
      )}
      <Divider />
      {/* One total on the surface. The total length is a row of its tooltip (Finances' Lifts row names it too). */}
      <CapacityLine row={row} lifts={lifts} summer={summer} t={t}
        more={{ label: t(HUB_LOC.liftsTotalLength), value: row ? <Num value={row.liftLengthM} unit={Unit.Length} /> : "–" }} />
    </>
  );
}
