/*
 * src/hub/LiftRiders.tsx - the picked lift's rows in the Lifts view (LiftRiderRows): Close lift, Edit, Delete lift, the day counts, the rider names
 * and the foot row. Real citizens ride our lifts in custody (C# SkiRiderSystem).
 * C# owns every value (Close lift is the saved SkiLiftService choice): a click sends a trigger, and C# answers by pushing the new value.
 * The name slots and the foot row keep their height when riders come and go, so the lift list below never moves.
 * A world click on a rider is not offered: the moving search tree would cost about 1.4 ms per tick for 500 riders.
 * Panel file (gate R11): LiftsView passes liftRiders$ in; nothing here subscribes.
 * Engine notes: EngineNotes/LiftRiders.tsx.md
 */
import { memo, useMemo, useState } from "react";
import type { ReactNode } from "react";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { LocalizedEntityName, Unit } from "cs2/l10n";
import { LIFT_CLOSED_WHY, LIFT_SERVICE, LIFT_STATE, LIFT_TOP_END, LIFT_WAIT, RIDER_FLAG, RIDER_LIST_MAX, entityId, hubTriggers } from "../bindings";
import type { LiftRiderCount, LiftRidersState, LiftRow, RiderRow } from "../bindings";
import { useT } from "../l10n";
import type { Translate } from "../l10n";
import { HUB_FMT, HUB_LOC, RIDER_STATE_TEXT, SKIER_LEVEL, riderStateEntry } from "./hubText";
import { LIFT_WHY_WORDS, liftLineRowOn, liftRidersSightseeing, liftStillOnWay, liftStillRiding, liftWhyIndex, summerPairCost } from "./hubRules";
import { Act, BandMarker, DeleteButton, InfoLine, LocText, Num, StableWidth, Tip, TipLines, ToggleAct, cx, numArg } from "./parts";
import styles from "./hub.module.scss";

/** The count row of a lift (LiftRow.entity = its base station), or undefined while C# lists none for it. */
export function riderCountOf(state: LiftRidersState, row: LiftRow | undefined): LiftRiderCount | undefined {
  if (!row || !state || !state.ready || !row.hasBase) return undefined;
  const id = entityId(row.entity);
  return (state.lifts ?? []).find((c) => c && entityId(c.entity) === id);
}

/** 1.1 hub life (H-B): the rider's level tooltip: "{LEVEL} skier" or "{LEVEL} snowboarder", and "Grew up here." for a local. None
 *  without a level (RiderRow.level -1: no skier data for that citizen). */
function riderTip(rider: RiderRow, t: Translate): JSX.Element | undefined {
  const level = rider.level | 0;
  if (level < 0 || level > 3) return undefined;
  const LEVEL = t(SKIER_LEVEL[level]);
  return (
    <TipLines lines={[
      (rider.flags & RIDER_FLAG.Board) !== 0
        ? <LocText key="l" entry={HUB_FMT.riderBoard} args={{ LEVEL }} /> : <LocText key="l" entry={HUB_FMT.riderSkis} args={{ LEVEL }} />,
      (rider.flags & RIDER_FLAG.Local) !== 0 && t(HUB_LOC.riderTipLocal),
    ]} />
  );
}

/** One name slot: the level mark (the rating mark of the hardest trails the rider chooses, band = level + 1, in a fixed box that stays
 *  empty without a level), the citizen's name and its state word; or an empty slot of the same height. */
const RiderSlot = memo(function RiderSlot({ rider, words, t }: { rider: RiderRow | undefined; words: readonly string[]; t: Translate }): JSX.Element {
  if (!rider) return <div className={styles.riderSlot} />;
  const level = rider.level | 0;
  return (
    <Tip tip={riderTip(rider, t)}>
      <div className={styles.riderSlot}>
        <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.liftFly }} onSelect={() => hubTriggers.selectRider(rider.entity)}>
          <div className={styles.riderLevel}>{level >= 0 && level <= 3 && <BandMarker band={level + 1} />}</div>
          <div className={styles.rowName}><LocalizedEntityName value={rider.name} /></div>
          <StableWidth samples={words} align="end" className={cx(styles.liftWord, styles.liftWordDim)}>
            {t(riderStateEntry(rider.state))}
          </StableWidth>
        </Button>
      </div>
    </Tip>
  );
}, (a, b) => a.t === b.t && a.words === b.words && a.rider === b.rider);

/** The picked lift's Edit. `on` = the lift tool is on from this Edit; onSelect opens it (editLift) or closes it. */
export interface LiftEdit {
  on: boolean;
  onSelect: () => void;
}

function EditAct({ edit, next }: { edit: LiftEdit; next: boolean }): JSX.Element {
  const t = useT();
  return <Act label={t(HUB_LOC.liftEdit)} on={edit.on} next={next} onSelect={edit.onSelect} />;
}

/** The whole lift with its stations; the second click within 4 s does it. One section goes with Edit or the bulldozer. */
function DeleteAct({ row }: { row: LiftRow }): JSX.Element {
  const t = useT();
  const [armed, setArmed] = useState(false);
  return (
    <div className={styles.liftDelete}>
      <DeleteButton labels={[t(HUB_LOC.liftDelete), t(HUB_LOC.deleteAgain)]} lines={[t(HUB_LOC.liftDeleteTip), t(HUB_LOC.liftDeleteTipLine)]}
        armed={armed} setArmed={setArmed} onDelete={() => hubTriggers.deleteLift(row.entity, row.top)} />
    </div>
  );
}

/** A picked lift that C# lists no rider count for: its Edit and Delete lift alone, in the Close row's place. */
export function LiftEditRow({ row, edit }: { row: LiftRow; edit: LiftEdit }): JSX.Element {
  return (
    <div className={cx(styles.quickRow, styles.liftCloseRow)}>
      <div />
      <div className={styles.liftActEnd}>
        <EditAct edit={edit} next={false} />
        <DeleteAct row={row} />
      </div>
    </div>
  );
}

/** The picked lift's rider rows. `riders` = liftRiders$; its list is this lift's only while `open` is this lift. */
export function LiftRiderRows({ row, riders, edit, summer, pairCost }: {
  row: LiftRow; riders: LiftRidersState; edit: LiftEdit; summer: boolean;
  /** hubRules.summerPairCost: the lower lift of a mid station */
  pairCost: ReturnType<typeof summerPairCost>;
}): JSX.Element | null {
  const t = useT();
  const words = useMemo(() => RIDER_STATE_TEXT.map((e) => t(e)), [t]);
  const serviceWords = useMemo(() => [t(HUB_LOC.liftServiceClosing), t(HUB_LOC.liftServiceClosed)], [t]);
  // The reason beside the word. The player's own Close says itself in its check box: no reason.
  const whyWords = useMemo(() => LIFT_WHY_WORDS.map((k) => t(HUB_LOC[k])), [t]);
  const whySamples = useMemo(() => serviceWords.flatMap((w) => whyWords.map((r, i) => (
    <LocText key={w + i} entry={HUB_FMT.liftServiceWhy} args={{ WORD: w, REASON: r }} />))), [serviceWords, whyWords]);
  const c = riderCountOf(riders, row);
  if (!c) return null;
  const complete = row.state === LIFT_STATE.Running || row.state === LIFT_STATE.Static;
  const listed = entityId(riders.open) === entityId(row.entity) ? riders.riders ?? [] : [];
  const more = entityId(riders.open) === entityId(row.entity) ? Math.max(0, riders.more | 0) : 0;
  const total = Math.max(0, c.chair | 0) + Math.max(0, c.line | 0);
  const long = c.wait === LIFT_WAIT.Long;
  const closing = c.service === LIFT_SERVICE.Closing;
  const serviceWord0 = closing ? serviceWords[0] : c.service === LIFT_SERVICE.Closed ? serviceWords[1] : "";
  const whyIndex = liftWhyIndex(c.closedWhy);
  // A ruin reads Closed whatever the service flags say
  const serviceWord = !serviceWord0 && c.closedWhy === LIFT_CLOSED_WHY.Destroyed ? serviceWords[1] : serviceWord0;
  const serviceShown: ReactNode = serviceWord && whyIndex >= 0
    ? <LocText entry={HUB_FMT.liftServiceWhy} args={{ WORD: serviceWord, REASON: whyWords[whyIndex] }} /> : serviceWord;
  // A ruin has no Close toggle (it is no complete lift): its row holds the word alone
  const ruin = c.closedWhy === LIFT_CLOSED_WHY.Destroyed && !complete;
  const sightseeing = liftRidersSightseeing(summer, row);   // sightseers: nobody skis from it
  const stillWay = liftStillOnWay(c);
  const slots: Array<RiderRow | undefined> = [];
  for (let i = 0; i < RIDER_LIST_MAX; i++) slots.push(listed[i]);
  return (
    <>
      {/* The Close row: the check box (a complete lift), the service word (a closed or ruined one), Edit (every lift). Delete lift stands in the last row:
          beside the longest service word it would run out of the panel */}
      <div className={cx(styles.quickRow, styles.liftCloseRow)}>
        {complete ? (
          <ToggleAct label={t(HUB_LOC.liftClose)} on={!!c.closed} onSelect={() => hubTriggers.setLiftClosed(row.entity, !c.closed)}
          tip={<TipLines lines={[
            t(HUB_LOC.liftCloseTip),
            t(HUB_LOC.liftCloseTipLine),
            row.costRunning >= 0 && { label: t(HUB_LOC.liftCostWhileRunning), value: <Num value={row.costRunning} unit={Unit.MoneyPerMonth} /> },
            row.costClosed >= 0 && { label: t(HUB_LOC.liftCostWhileClosed), value: <Num value={row.costClosed} unit={Unit.MoneyPerMonth} /> },
            t(HUB_LOC.liftCloseTipDay),
            c.shared >= 2 && <LocText key="shared" entry={HUB_FMT.liftCloseTipShared} args={{ N: numArg(c.shared, Unit.Integer) }} />,
          ]} />} />
        ) : <div />}
        <div className={styles.liftActEnd}>
          {(complete || ruin) && (
            <StableWidth samples={[...serviceWords, ...whySamples]} align="end" className={cx(styles.liftWord, closing ? styles.liftWordWarn : styles.liftWordDim)}>
              {serviceShown}
            </StableWidth>
          )}
          <EditAct edit={edit} next={complete || ruin} />
        </div>
      </div>
      {pairCost && (
        <>
          <div className={cx(styles.quickRow, styles.liftCloseRow)}>
            <ToggleAct label={t(HUB_LOC.liftSummer)} on={row.summer === 1} onSelect={() => hubTriggers.setLiftSummer(row.entity, row.summer !== 1)}
              tip={<TipLines lines={[
                t(HUB_LOC.liftSummerTip),
                { label: t(HUB_LOC.liftCostWhileRunning), value: <Num value={pairCost.running} unit={Unit.MoneyPerMonth} /> },
                { label: t(HUB_LOC.liftCostWhileClosed), value: <Num value={pairCost.closed} unit={Unit.MoneyPerMonth} /> },
              ]} />} />
          </div>
          <InfoLine label={t(HUB_LOC.liftSummerCost)} value={<Num value={pairCost.now} unit={Unit.MoneyPerMonth} />} />
        </>
      )}
      {/* a closed lift's riders ride down or out; nobody boards (hubRules.liftStillRiding) */}
      <InfoLine label={t(liftStillRiding(c) ? HUB_LOC.liftRidersStillRiding : HUB_LOC.liftRidersRiding)} value={<Num value={c.chair} unit={Unit.Integer} />}
        tip={t(liftStillRiding(c) ? HUB_LOC.liftRidersStillRidingTip : HUB_LOC.liftRidersRidingTip)} />
      {!sightseeing && (
        <InfoLine
          label={t(HUB_LOC.liftRidersSkiing)}
          value={<Num value={c.skiing} unit={Unit.Integer} />}
          tip={<TipLines lines={[t(HUB_LOC.liftRidersSkiingTip), c.topEnd === LIFT_TOP_END.Nowhere && t(HUB_LOC.liftTopNowhere)]} />}
        />
      )}
      {/* no In line on a lift closed for good today: its line turns back (hubRules.liftLineRowOn) */}
      {liftLineRowOn(c) && <InfoLine
        label={t(HUB_LOC.liftRidersLine)}
        value={<Num value={c.line} unit={Unit.Integer} />}
        flag={long ? t(HUB_LOC.liftWaitLong) : undefined}
        tip={<TipLines lines={[
          t(HUB_LOC.liftRidersLineTip),
          long && t(HUB_LOC.liftWaitLongTip),
          c.held > 0 && <LocText key="held" entry={HUB_FMT.liftRidersHeldTip} args={{ N: numArg(c.held, Unit.Integer) }} />,
        ]} />}
      />}
      <InfoLine label={t(stillWay ? HUB_LOC.liftRidersStillWay : HUB_LOC.liftRidersWay)} value={<Num value={c.way} unit={Unit.Integer} />}
        tip={t(stillWay ? HUB_LOC.liftRidersStillWayTip : sightseeing ? HUB_LOC.liftRidersWayTipSightseeing : HUB_LOC.liftRidersWayTip)} />
      {slots.map((r, i) => i === 0 && !r && total === 0
        ? <div key={i} className={styles.riderSlot}><div className={styles.riderNone}>{t(HUB_LOC.liftRidersNone)}</div></div>
        : <RiderSlot key={i} rider={r} words={words} t={t} />)}
      <div className={styles.riderFoot}>
        <div className={styles.riderMore}>
          {more > 0 ? <LocText entry={HUB_FMT.liftRidersMore} args={{ N: numArg(more, Unit.Integer) }} /> : ""}
        </div>
        {total > 0 && (
          <Tip tip={t(sightseeing ? HUB_LOC.followRiderTip : HUB_LOC.followSkierTip)}>
            <Button focusKey={FOCUS_DISABLED} variant="flat" className={cx(styles.actionButton, styles.fitText)} onSelect={() => hubTriggers.followSkier(row.entity)}>
              {t(sightseeing ? HUB_LOC.followRider : HUB_LOC.followSkier)}
            </Button>
          </Tip>
        )}
        <DeleteAct row={row} />
      </div>
    </>
  );
}
