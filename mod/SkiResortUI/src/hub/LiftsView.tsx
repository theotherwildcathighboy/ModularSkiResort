/*
 * src/hub/LiftsView.tsx - the Lifts view: the shown area's lifts and their totals.
 * Rows: census rows whose `sign` is the shown area (Entity.Null = Not linked), in C#'s order. Each row is a LiftLine2 (LiftTable.tsx).
 * Two always-shown totals follow. React key = liftId (entity/top) plus "#n" for a repeat: two unfinished lines from one station are
 * two census rows with the same (entity, top).
 * Click -> focused$ + focusLift (C# flies to the gap while a section is missing).
 * Pen -> rename(row.entity, text). C# renames the base station, else the top.
 * T168: the Resort Planner's plan sheet (LiftSheetAside) sits on top while the planner is closed and lifts are planned.
 * One list, no pager: this view and the Runs view may scroll. Panel file (gate R11): subscribes resorts$, selectedResort$, lifts$, liftRiders$.
 * Contract 64 (1.1 L3): the picked lift's rider rows (LiftRiders.tsx LiftRiderRows) open under its row as one expanded block (.liftOpen: the
 * row and its .liftDetail share the focus tint), so the rows plainly belong to that lift. Nothing is drawn while no lift is picked or while
 * C# lists no count for it. The view tells C# which lift's riders to list (ridersOpen: the picked row's base station, Null when none or on
 * unmount). "Follow a skier" is in the block and follows a rider of that lift.
 * Contract 94 (r29 objectactions, DECISIONS 821): the block's first row ends in Edit, on every picked lift (a lift with no rider count shows
 * that row alone): editLift opens THE lift tool on this lift (the lift-line tile's entry; its first step is the section redo) and flies the
 * camera there. editLift$ remembers which lift's Edit opened it, so only that Edit is lit while liftLine$ is active; a click on a lit Edit
 * closes the tool (liftLineToggle). The tool closing by any path clears editLift$. Subscribes liftLine$ too.
 * r47 (r45 check: an unfolded lift row would not collapse): a click on the open row's header folds it (hubRules.pickFolds; no camera
 * fly), and a view switch (this view unmounts) folds a picked lift, as the Overview closes its Sync card.
 */
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import type { RefObject } from "react";
import { useValue } from "cs2/api";
import { Unit } from "cs2/l10n";
import { LIFT_FEED, NULL_ENTITY, entityId, hubTriggers, liftLine$, liftRiders$, lifts$, resorts$, selectedResort$ } from "../bindings";
import type { LiftRow } from "../bindings";
import { useT } from "../l10n";
import { liftTypesOf, loneStations, partnerPlaced, pickFolds } from "./hubRules";
import { NO_FOCUS, editLift$, focused$ } from "./hubState";
import { HUB_FMT, HUB_LOC, LIFT_ROW_DEBRIS, LIFT_ROW_STORM, LIFT_STATUS_TEXT, LIFT_TYPE } from "./hubText";
import { LiftLine2, liftId } from "./LiftTable";
import { LiftEditRow, LiftRiderRows, riderCountOf } from "./LiftRiders";
import type { LiftEdit } from "./LiftRiders";
import { Divider, InfoLine, LocText, Num, TipLines, cx, numArg } from "./parts";
import { LiftSheetAside } from "./QuickRunsControls";
import { currentResort, liftsOf, resortEntries } from "./resortData";
import styles from "./hub.module.scss";

export function LiftsView({ listRef }: { listRef: RefObject<HTMLDivElement> }): JSX.Element {
  const t = useT();
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const liftRows = useValue(lifts$);
  const focused = useValue(focused$);
  const riders = useValue(liftRiders$);
  const liftTool = useValue(liftLine$);
  const editing = useValue(editLift$);
  const [renaming, setRenaming] = useState<string | null>(null);

  // The status words plus r15's Storm / Debris (hubRules.liftRowShown): the word cell's StableWidth samples, so a row never changes width
  const words = useMemo(() => [...LIFT_STATUS_TEXT, LIFT_ROW_STORM, LIFT_ROW_DEBRIS].map((e) => t(e)), [t]);
  // r15 (slot 9 note): why each lift takes no riders now (LiftRiderCount.closedWhy), by base station: a Running row reads closed
  const whyOf = useMemo(() => {
    const m = new Map<string, number>();
    if (riders && riders.ready) for (const c of riders.lifts ?? []) if (c && c.closedWhy > 0) m.set(entityId(c.entity), c.closedWhy);
    return m;
  }, [riders]);
  // r65 (contract 96): why a lift gets no riders (LiftRiderCount.feed), by base station; only the two "no riders" reasons are kept
  const feedOf = useMemo(() => {
    const m = new Map<string, number>();
    if (riders && riders.ready) for (const c of riders.lifts ?? []) if (c && (c.feed === LIFT_FEED.NoWayIn || c.feed === LIFT_FEED.OnlyFromUnfed)) m.set(entityId(c.entity), c.feed);
    return m;
  }, [riders]);
  // StableWidth samples for the type words: every known type, so a row's cell never changes width
  const allTypeWords = useMemo(() => Object.keys(LIFT_TYPE).map((k) => t(LIFT_TYPE[k])), [t]);
  const onPick = useCallback((row: LiftRow) => {
    const f = focused$.value;
    if (pickFolds(f.kind === "lift" ? `${entityId(f.entity)}/${entityId(f.top)}` : "", liftId(row))) {
      focused$.update(NO_FOCUS);   // r47: a second click on the open row folds it
      return;
    }
    focused$.update({ kind: "lift", entity: row.entity, top: row.top });
    hubTriggers.focusLift(row.entity, row.top);
  }, []);
  const onPen = useCallback((row: LiftRow) => {
    const id = liftId(row);
    setRenaming((r) => (r === id ? null : id));
  }, []);
  const onRename = useCallback((row: LiftRow, text: string) => {
    setRenaming(null);
    hubTriggers.rename(row.entity, text);
  }, []);
  const onRenameClose = useCallback(() => setRenaming(null), []);
  // r29: the tool closed (on -> off) by any path: no lift's Edit is lit any more
  const toolWas = useRef(liftTool.active);
  useEffect(() => {
    if (toolWas.current && !liftTool.active) editLift$.update("");
    toolWas.current = liftTool.active;
  }, [liftTool.active]);

  const row = currentResort(resortEntries(resorts), selected).row;
  const lifts = liftsOf(liftRows, selected);
  // Lone stations pair across rows (the census never puts both on one row)
  const lone = loneStations(lifts);
  const typeWords = liftTypesOf(lifts).length >= 2 ? allTypeWords : null;
  const focusedId = focused.kind === "lift" ? `${entityId(focused.entity)}/${entityId(focused.top)}` : "";
  const keyCount = new Map<string, number>();
  // Contract 64: the picked lift of this area (a row with a base station lists riders)
  const focusedRow = focusedId ? lifts.find((l) => liftId(l) === focusedId) : undefined;
  const openKey = focusedRow && focusedRow.hasBase ? entityId(focusedRow.entity) : "";
  useEffect(() => {
    hubTriggers.ridersOpen(focusedRow && focusedRow.hasBase ? focusedRow.entity : NULL_ENTITY);
    // keyed on the base station, not on the row object (a stats push renews it)
  }, [openKey]);
  useEffect(() => () => {
    hubTriggers.ridersOpen(NULL_ENTITY);
    if (focused$.value.kind === "lift") focused$.update(NO_FOCUS);   // r47: a view switch folds the picked lift
  }, []);
  // r29: the picked lift's Edit, lit while the tool is on from it; a lit one closes the tool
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
  const detail = !focusedRow || !edit ? null
    : riderCountOf(riders, focusedRow) ? <LiftRiderRows key={openKey} row={focusedRow} riders={riders} edit={edit} />
    : <LiftEditRow edit={edit} />;

  return (
    <>
      <LiftSheetAside />
      {lifts.length === 0 ? (
        <div className={styles.dimLine}>{t(HUB_LOC.liftsEmpty)}</div>
      ) : (
        <div ref={listRef} className={cx(styles.list, styles.listAll)}>
          {lifts.map((l) => {
            const id = liftId(l);
            const seen = keyCount.get(id) ?? 0;
            keyCount.set(id, seen + 1);
            return { l, id, seen };
          }).map(({ l, id, seen }) => {
            const line = (
              <LiftLine2
                key={seen === 0 ? id : `${id}#${seen}`}
                row={l}
                partner={partnerPlaced(l, lone)}
                t={t}
                words={words}
                why={l.hasBase ? whyOf.get(entityId(l.entity)) ?? 0 : 0}
                feed={l.hasBase ? feedOf.get(entityId(l.entity)) ?? 0 : 0}
                typeWords={typeWords}
                focused={id === focusedId}
                renaming={seen === 0 && id === renaming}
                onPick={onPick}
                onPen={onPen}
                onRename={onRename}
                onRenameClose={onRenameClose}
              />
            );
            if (!detail || seen !== 0 || id !== focusedId) return line;
            return (
              <div key={id} className={styles.liftOpen}>
                {line}
                <div className={styles.liftDetail}>{detail}</div>
              </div>
            );
          })}
        </div>
      )}
      <Divider />
      {/* One total on the surface (DECISIONS 613). The total length is a row of its tooltip (Finances' Lifts row names it too). */}
      <InfoLine
        label={t(HUB_LOC.liftsTotalCapacity)}
        value={row && row.capacityPerHour >= 0 ? <LocText entry={HUB_FMT.capacityValue} args={{ CAP: numArg(row.capacityPerHour, Unit.Integer) }} /> : "–"}
        tip={<TipLines lines={[
          t(HUB_LOC.liftsTotalCapacityTip),
          { label: t(HUB_LOC.liftsTotalLength), value: row ? <Num value={row.liftLengthM} unit={Unit.Length} /> : "–" },
        ]} />}
      />
    </>
  );
}
