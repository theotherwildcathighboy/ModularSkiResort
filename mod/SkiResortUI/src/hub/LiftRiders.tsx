/*
 * src/hub/LiftRiders.tsx - contract 64: the riders of the Lifts view. Real citizens ride our lifts in custody (C# SkiRiderSystem).
 * LiftRiderRows: the picked lift's rows in the view's context area (one context area, nothing when idle: the Runs view's idiom).
 *   - Close lift: a check box (an on / off feature is a ToggleAct, DESIGN-SYSTEM.md). C# owns the value (LiftRiderCount.closed, the saved
 *     SkiLiftService choice): a click sends !closed, and C# answers by pushing it. Its right end says Closing (caution: skiers still
 *     ride to the top) or Closed (LIFT_SERVICE), in a fixed-width cell. The tooltip adds the line's fate and, when 2 or more lifts load at
 *     the base station (LQ6), that the choice closes all of them. Drawn only for a complete lift with a base station.
 *   - Edit (contract 94): at the right end of the same row, on every picked lift. It opens THE lift tool on
 *     this lift (editLift: the lift-line tile's entry, whose first step is the section redo) and the camera flies there. It is lit while
 *     that tool is on from this Edit, and a click then closes it (liftLineToggle). LiftsView owns the state (LiftEdit). A picked lift that
 *     C# lists no count for (no base station, or the riders off) shows this row alone (LiftEditRow).
 *   - Riding, Skiing, In line, On the way, Wait: five data rows (DayCounts: on the carriers, on a run after the lift (contract 65),
 *     standing in line + held, walking or back down hidden). The wait is C#'s (LiftRiderRules: line x 3600 / capacity, the ride time's clock); a wait
 *     longer than the ride carries the warning flag (LIFT_WAIT.Long: the lift limits the skiers it serves).
 *   - Up to RIDER_LIST_MAX rider names in fixed slots, then one "{N} more riders" slot. The slots keep their height when riders come and go,
 *     so the lift list below never moves. A name click selects that citizen (selectRider: the game's citizen panel opens). A world click
 *     on a rider is not offered (the moving search tree would cost 1.4 ms per tick for 500 riders, SPIKE-RESULTS Problem 4).
 *   - The foot row: "{N} more riders" and "Follow a skier" (this lift's riders only, drawn while it has one). C# picks a rider (on a chair
 *     when any) and starts the game's follow camera. The row keeps its height without the button.
 *   - A lift closed for good today (the player's Close, no open trail, a ruin, the night) drops In line (hubRules.liftLineRowOn).
 *   - A summer tram carries sightseers (hubRules.liftRidersSightseeing): no Skiing row, the foot button reads "Follow a rider". A closed
 *     lift's walkers already out of their lodge read "Still on the way" (hubRules.liftStillOnWay; C# keeps the others inside).
 * The names are the game's Name shape (RiderRow.name), rendered by LocalizedEntityName as vanilla's citizen lists do.
 * A level mark before each name (RiderRow.level, contract 76) and a slot tooltip with the level and the board.
 * Panel file (gate R11): LiftsView passes liftRiders$ in; nothing here subscribes.
 */
import { memo, useMemo } from "react";
import type { ReactNode } from "react";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { LocalizedEntityName, Unit } from "cs2/l10n";
import { LIFT_CLOSED_WHY, LIFT_SERVICE, LIFT_STATE, LIFT_TOP_END, LIFT_WAIT, RIDER_FLAG, RIDER_LIST_MAX, entityId, hubTriggers } from "../bindings";
import type { LiftRiderCount, LiftRidersState, LiftRow, RiderRow } from "../bindings";
import { useT } from "../l10n";
import type { Translate } from "../l10n";
import { HUB_FMT, HUB_LOC, RIDER_STATE_TEXT, SKIER_LEVEL, riderStateEntry } from "./hubText";
import { LIFT_WHY_WORDS, liftLineRowOn, liftRidersSightseeing, liftStillOnWay, liftStillRiding, liftWhyIndex } from "./hubRules";
import { Act, BandMarker, InfoLine, LocText, Num, StableWidth, Tip, TipLines, ToggleAct, cx, numArg } from "./parts";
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

/** A picked lift that C# lists no rider count for: its Edit alone, in the Close row's place. */
export function LiftEditRow({ edit }: { edit: LiftEdit }): JSX.Element {
  return (
    <div className={cx(styles.quickRow, styles.liftCloseRow)}>
      <div />
      <EditAct edit={edit} next={false} />
    </div>
  );
}

/** The picked lift's rider rows. `riders` = liftRiders$; its list is this lift's only while `open` is this lift. */
export function LiftRiderRows({ row, riders, edit, summer }: { row: LiftRow; riders: LiftRidersState; edit: LiftEdit; summer: boolean }): JSX.Element | null {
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
  const sightseeing = liftRidersSightseeing(summer, row.type);   // a summer tram: sightseers, nobody skis from it
  const stillWay = liftStillOnWay(c);
  const slots: Array<RiderRow | undefined> = [];
  for (let i = 0; i < RIDER_LIST_MAX; i++) slots.push(listed[i]);
  return (
    <>
      {/* The Close row: the check box (a complete lift), the service word (a closed or ruined one), Edit (every lift) */}
      <div className={cx(styles.quickRow, styles.liftCloseRow)}>
        {complete ? (
          <ToggleAct label={t(HUB_LOC.liftClose)} on={!!c.closed} onSelect={() => hubTriggers.setLiftClosed(row.entity, !c.closed)}
          tip={<TipLines lines={[
            t(HUB_LOC.liftCloseTip),
            t(HUB_LOC.liftCloseTipLine),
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
      </div>
    </>
  );
}
