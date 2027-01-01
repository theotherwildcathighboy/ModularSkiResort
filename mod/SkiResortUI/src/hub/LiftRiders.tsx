/*
 * src/hub/LiftRiders.tsx - the picked lift's card in the Lifts view (LiftDetail): the parts of LiftCard.tsx, the riders by name, and the buttons.
 * Real citizens ride our lifts in custody (C# SkiRiderSystem).
 * C# owns every value (Close lift is the saved SkiLiftService choice): a click sends a trigger, and C# answers by pushing the new value.
 * A world click on a rider is not offered: the moving search tree would cost about 1.4 ms per tick for 500 riders.
 * Panel file (gate R11): LiftsView passes liftRiders$ in; nothing here subscribes.
 * Engine notes: EngineNotes/LiftRiders.tsx.md
 */
import { memo, useMemo, useState } from "react";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { LocalizedEntityName, Unit } from "cs2/l10n";
import { LIFT_STATE, RIDER_FLAG, RIDER_LIST_MAX, entityId, hubTriggers } from "../bindings";
import type { LiftRiderCount, LiftRidersState, LiftRow, RiderRow } from "../bindings";
import { useT } from "../l10n";
import type { Translate } from "../l10n";
import { FiguresFold, StarRow } from "./cardParts";
import { Fold } from "./fit";
import { HUB_FMT, HUB_LOC, RIDER_STATE_TEXT, SKIER_LEVEL, riderStateEntry } from "./hubText";
import { liftRidersSightseeing, summerPairCost } from "./hubRules";
import { LiftFigures, LiftPicture, LiftState, LiftTimesBars, liftPictureShown } from "./LiftCard";
import type { LiftInfo } from "./LiftTable";
import { Act, BandMarker, DeleteButton, InfoLine, LocText, Num, StableWidth, Tip, TipLines, ToggleAct, cx, numArg } from "./parts";
import type { StarGain } from "./starRules";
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

/** The names of the lift's riders and the number of the others. `riders.open` = the lift that C# lists. */
function RiderList({ row, riders, total, t }: { row: LiftRow; riders: LiftRidersState; total: number; t: Translate }): JSX.Element {
  const words = useMemo(() => RIDER_STATE_TEXT.map((e) => t(e)), [t]);
  const open = entityId(riders.open) === entityId(row.entity), listed = open ? riders.riders ?? [] : [];
  const more = open ? Math.max(0, riders.more | 0) : 0;
  const slots: Array<RiderRow | undefined> = [];
  for (let i = 0; i < Math.min(total, RIDER_LIST_MAX); i++) slots.push(listed[i]);
  return (
    <>
      {slots.map((r, i) => <RiderSlot key={i} rider={r} words={words} t={t} />)}
      {more > 0 && <div className={styles.dimLine}><LocText entry={HUB_FMT.liftRidersMore} args={{ N: numArg(more, Unit.Integer) }} /></div>}
    </>
  );
}

/** Close lift, Edit, Follow a skier, Delete lift. A lift without a rider count, or a ruin, has no Close lift. */
function LiftButtons({ row, c, edit, total, sightseeing, t }: { row: LiftRow; c: LiftRiderCount | undefined; edit: LiftEdit; total: number; sightseeing: boolean; t: Translate }): JSX.Element {
  const complete = row.state === LIFT_STATE.Running || row.state === LIFT_STATE.Static;
  return (
    <div className={cx(styles.quickRow, styles.liftButtons)}>
      {c && complete && (
        <ToggleAct label={t(HUB_LOC.liftClose)} on={!!c.closed} onSelect={() => hubTriggers.setLiftClosed(row.entity, !c.closed)}
          tip={<TipLines lines={[
            t(HUB_LOC.liftCloseTip),
            t(HUB_LOC.liftCloseTipLine),
            row.costRunning >= 0 && { label: t(HUB_LOC.liftCostWhileRunning), value: <Num value={row.costRunning} unit={Unit.MoneyPerMonth} /> },
            row.costClosed >= 0 && { label: t(HUB_LOC.liftCostWhileClosed), value: <Num value={row.costClosed} unit={Unit.MoneyPerMonth} /> },
            t(HUB_LOC.liftCloseTipDay),
            c.shared >= 2 && <LocText key="shared" entry={HUB_FMT.liftCloseTipShared} args={{ N: numArg(c.shared, Unit.Integer) }} />,
          ]} />} />
      )}
      <Act label={t(HUB_LOC.liftEdit)} on={edit.on} next={!!c && complete} onSelect={edit.onSelect} />
      {total > 0 && <Act label={t(sightseeing ? HUB_LOC.followRider : HUB_LOC.followSkier)} tip={t(sightseeing ? HUB_LOC.followRiderTip : HUB_LOC.followSkierTip)} next onSelect={() => hubTriggers.followSkier(row.entity)} />}
      <DeleteAct row={row} />
    </div>
  );
}

/** The card of the picked lift, under its row. */
export function LiftDetail({ row, riders, info, edit, pairCost, gain }: {
  row: LiftRow; riders: LiftRidersState; info: LiftInfo; edit: LiftEdit; gain: StarGain | null;
  /** hubRules.summerPairCost: the lower lift of a mid station */
  pairCost: ReturnType<typeof summerPairCost>;
}): JSX.Element {
  const t = useT();
  const c = riderCountOf(riders, row);
  const total = c ? Math.max(0, c.chair | 0) + Math.max(0, c.line | 0) : 0;
  return (
    <>
      <LiftState row={row} info={info} c={c} t={t} />
      {c && liftPictureShown(row, c, info.why) && <LiftPicture row={row} c={c} summer={info.summer} t={t} />}
      {c && info.why === 0 && <LiftTimesBars row={row} c={c} t={t} />}
      <StarRow gain={gain} />
      <FiguresFold view="liftCard" id="figures" value={row.costMonth >= 0 ? <Num value={row.costMonth} unit={Unit.MoneyPerMonth} /> : ""}><LiftFigures row={row} info={info} c={c} t={t} /></FiguresFold>
      {total > 0 && (
        <Fold view="liftCard" id="riders" label={t(HUB_LOC.liftRidersFold)} value={<Num value={total} unit={Unit.Integer} />}><RiderList row={row} riders={riders} total={total} t={t} /></Fold>
      )}
      {pairCost && (
        <>
          <div className={styles.quickRow}>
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
      <LiftButtons row={row} c={c} edit={edit} total={total} sightseeing={liftRidersSightseeing(info.summer, row)} t={t} />
    </>
  );
}
