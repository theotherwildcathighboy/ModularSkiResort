/*
 * src/hub/LiftRiders.tsx - contract 63 (1.1 L3): the riders of the Lifts view. Real citizens ride our lifts in custody (C# SkiRiderSystem).
 * LiftRiderRows: the picked lift's rows in the view's context area (one context area, nothing when idle: the Runs view's idiom).
 *   - Close lift: a check box (an on / off feature is a ToggleAct). C# owns the value (LiftRiderCount.closed): a click sends !closed, and C#
 *     answers by pushing it. Drawn only for a complete lift with a base station (nothing to close otherwise).
 *   - Riding, In line, Wait: three data rows. The wait is C#'s (LiftRiderRules: line x 3600 / capacity, the ride time's clock); a wait
 *     longer than the ride carries the warning flag (LIFT_WAIT.Long: the lift limits the skiers it serves).
 *   - Up to RIDER_LIST_MAX rider names in fixed slots, then one "{N} more riders" slot. The slots keep their height when riders come and go,
 *     so the lift list below never moves. A name click selects that citizen (selectRider: the game's citizen panel opens). A world click
 *     on a rider is not offered (the moving search tree would cost 1.4 ms per tick for 500 riders, SPIKE-RESULTS Problem 4).
 * FollowSkierLine: "Follow a skier", drawn only while a lift of the shown area has a rider. C# picks a rider (on a chair when any) and
 *   starts the game's follow camera.
 * The names are the game's Name shape (RiderRow.name), rendered by LocalizedEntityName as vanilla's citizen lists do.
 * Panel file (gate R11): LiftsView passes liftRiders$ in; nothing here subscribes.
 */
import { memo, useMemo } from "react";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { LocalizedEntityName, Unit } from "cs2/l10n";
import { LIFT_STATE, LIFT_WAIT, RIDER_LIST_MAX, entityId, hubTriggers } from "../bindings";
import type { Entity } from "cs2/utils";
import type { LiftRiderCount, LiftRidersState, LiftRow, RiderRow } from "../bindings";
import { useT } from "../l10n";
import type { Translate } from "../l10n";
import { HUB_FMT, HUB_LOC, RIDER_STATE_TEXT, riderStateEntry } from "./hubText";
import { InfoLine, LocText, Num, StableWidth, Tip, TipLines, cx, numArg } from "./parts";
import { ToggleAct } from "./QuickRunsControls";
import styles from "./hub.module.scss";

/** The count row of a lift (LiftRow.entity = its base station), or undefined while C# lists none for it. */
export function riderCountOf(state: LiftRidersState, row: LiftRow | undefined): LiftRiderCount | undefined {
  if (!row || !state || !state.ready || !row.hasBase) return undefined;
  const id = entityId(row.entity);
  return (state.lifts ?? []).find((c) => c && entityId(c.entity) === id);
}

/** Riders on the lifts of the shown area (the Follow line's condition). */
export function areaRiders(state: LiftRidersState): number {
  if (!state || !state.ready) return 0;
  let n = 0;
  for (const c of state.lifts ?? []) if (c) n += Math.max(0, c.chair | 0) + Math.max(0, c.line | 0);
  return n;
}

/** One name slot: the citizen's name and its state word, or an empty slot of the same height. */
const RiderSlot = memo(function RiderSlot({ rider, words, t }: { rider: RiderRow | undefined; words: readonly string[]; t: Translate }): JSX.Element {
  if (!rider) return <div className={styles.riderSlot} />;
  return (
    <div className={styles.riderSlot}>
      <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.liftFly }} onSelect={() => hubTriggers.selectRider(rider.entity)}>
        <div className={styles.rowName}><LocalizedEntityName value={rider.name} /></div>
        <StableWidth samples={words} align="end" className={cx(styles.liftWord, styles.liftWordDim)}>
          {t(riderStateEntry(rider.state))}
        </StableWidth>
      </Button>
    </div>
  );
}, (a, b) => a.t === b.t && a.words === b.words && a.rider === b.rider);

/** The picked lift's rider rows. `riders` = liftRiders$; its list is this lift's only while `open` is this lift. */
export function LiftRiderRows({ row, riders }: { row: LiftRow; riders: LiftRidersState }): JSX.Element | null {
  const t = useT();
  const words = useMemo(() => RIDER_STATE_TEXT.map((e) => t(e)), [t]);
  const c = riderCountOf(riders, row);
  if (!c) return null;
  const complete = row.state === LIFT_STATE.Running || row.state === LIFT_STATE.Static;
  const listed = entityId(riders.open) === entityId(row.entity) ? riders.riders ?? [] : [];
  const more = entityId(riders.open) === entityId(row.entity) ? Math.max(0, riders.more | 0) : 0;
  const total = Math.max(0, c.chair | 0) + Math.max(0, c.line | 0);
  const long = c.wait === LIFT_WAIT.Long;
  const slots: Array<RiderRow | undefined> = [];
  for (let i = 0; i < RIDER_LIST_MAX; i++) slots.push(listed[i]);
  return (
    <>
      {complete && (
        <div className={styles.quickRow}>
          <ToggleAct label={t(HUB_LOC.liftClose)} tip={t(HUB_LOC.liftCloseTip)} on={!!c.closed}
            onSelect={() => hubTriggers.setLiftClosed(row.entity, !c.closed)} />
        </div>
      )}
      <InfoLine label={t(HUB_LOC.liftRidersRiding)} value={<Num value={c.chair} unit={Unit.Integer} />} tip={t(HUB_LOC.liftRidersRidingTip)} />
      <InfoLine
        label={t(HUB_LOC.liftRidersLine)}
        value={<Num value={c.line} unit={Unit.Integer} />}
        tip={<TipLines lines={[
          t(HUB_LOC.liftRidersLineTip),
          c.held > 0 && <LocText key="held" entry={HUB_FMT.liftRidersHeldTip} args={{ N: numArg(c.held, Unit.Integer) }} />,
        ]} />}
      />
      <InfoLine
        label={t(HUB_LOC.liftWait)}
        value={c.waitS > 0 ? <LocText entry={HUB_FMT.liftRideMin} args={{ MIN: numArg(c.waitS / 60, Unit.FloatSingleFraction) }} /> : "–"}
        flag={long ? t(HUB_LOC.liftWaitLong) : undefined}
        tip={<TipLines lines={[t(HUB_LOC.liftWaitTip), long && t(HUB_LOC.liftWaitLongTip)]} />}
      />
      {slots.map((r, i) => i === 0 && !r && total === 0
        ? <div key={i} className={styles.riderSlot}><div className={styles.riderNone}>{t(HUB_LOC.liftRidersNone)}</div></div>
        : <RiderSlot key={i} rider={r} words={words} t={t} />)}
      <div className={styles.riderMore}>
        {more > 0 ? <LocText entry={HUB_FMT.liftRidersMore} args={{ N: numArg(more, Unit.Integer) }} /> : ""}
      </div>
    </>
  );
}

/** "Follow a skier": one action line, only while a lift of the shown area has a rider. */
export function FollowSkierLine({ sign, riders }: { sign: Entity; riders: LiftRidersState }): JSX.Element | null {
  const t = useT();
  if (areaRiders(riders) === 0) return null;
  return (
    <div className={styles.syncLine}>
      <Tip tip={t(HUB_LOC.followSkierTip)}>
        <Button focusKey={FOCUS_DISABLED} variant="flat" className={cx(styles.actionButton, styles.fitText)} onSelect={() => hubTriggers.followSkier(sign)}>
          {t(HUB_LOC.followSkier)}
        </Button>
      </Tip>
    </div>
  );
}
