/*
 * src/hub/Operations.tsx - the grooming sheds and pump houses in the Buildings view (OperationsFold, GunlessLine, GuestLossLine, SnowOrderFold) and the notice line of
 * the season a city from an older version gets without them (OperationsNotice, at the top of the panel body).
 * A building's fold is its panel: how many groomers or pumps it has, buy and sell one, what they do tonight or now, its upkeep. The work
 * lines are the ski area's (its buildings of one kind work together); with two or more the tooltip says so.
 * Every number is C#'s (operations$, buildings$, runLive$); the rules here are buildingRules.ts.
 * The views subscribe the bindings and pass them down; nothing here subscribes one (folds$ / foldLast$ are the UI's own).
 */
import { useState } from "react";
import { useValue } from "cs2/api";
import { Unit } from "cs2/l10n";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import type { Entity } from "cs2/utils";
import { BUILDING_KIND, BUILDING_STATE, SNOW_ORDER_STEP, entityId, hubTriggers } from "../bindings";
import type { BuildingRow, OperationsArea, OperationsState, RunLive, RunRow } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import {
  GROOMER_HA, LOSS_NAMES_MAX, ORDER_WORDS, PUMP_COLD, PUMP_HA, PUMP_STOP_C, PUMP_TEMP_C, PUMP_WARM, OPS_UNITS_MAX, orderWord, pumpHaAt,
} from "./buildingRules";
import type { OrderWord } from "./buildingRules";
import { BuyRow } from "./cardParts";
import { CardButtons } from "./CardRow";
import { GLYPH_FOLD_CLOSED, GLYPH_FOLD_OPEN } from "./fit";
import { TRAIL_TOGGLE_GLYPH } from "./hubIcons";
import { foldLast$, folds$, isFoldOpen, toggleFold } from "./hubState";
import { isCatTrackRow } from "./hubRules";
import { HUB_FMT, HUB_LOC, monthName } from "./hubText";
import { BandMarker, Glyph, InfoLine, LocText, Num, StableWidth, Tip, TipLines, areaArg, cx, numArg, useResetAfter, useUnits } from "./parts";
import { gunLineOf, runTitle } from "./RunList";
import { CLICK_SOUND } from "./sounds";
import styles from "./hub.module.scss";

const VIEW = "buildings";
const ORDER_FOLD = "snowOrder";

/** "One season without them": the notice at the top of the panel, until the player closes it or the season starts. */
export function OperationsNotice({ state }: { state: OperationsState }): JSX.Element {
  const t = useT();
  return (
    <div className={styles.syncLine}>
      <div className={styles.syncWords}><LocText entry={HUB_FMT.opsNotice} args={{ MONTH: monthName(state.startMonth, t) }} /></div>
      <div className={styles.syncGap}>
        <Button focusKey={FOCUS_DISABLED} variant="flat" className={cx(styles.actionButton, styles.fitText)} onSelect={() => hubTriggers.operationsNoticeClose()}>
          {t(HUB_LOC.opsNoticeClose)}
        </Button>
      </div>
    </div>
  );
}

/** The facts of a grooming shed or a pump house, while its row's fold is open. */
export function OperationsFold({ r, state, area, t }: { r: BuildingRow; state: OperationsState; area: OperationsArea | null; t: Translate }): JSX.Element {
  const imperial = useUnits().lengthImperial;
  const shed = r.kind === BUILDING_KIND.GroomingShed;
  const n = (v: number): JSX.Element | string => numArg(v, Unit.Integer);
  const money = (v: number): JSX.Element | string => numArg(v, Unit.Money);
  const temp = (c: number): JSX.Element | string => numArg(c, Unit.Temperature, false, false);
  const canBuy = shed ? state.canBuyGroomer : state.canBuyPump, price = money(shed ? state.groomerBuy : state.pumpBuy);
  const works = r.state === BUILDING_STATE.Open && !!area;
  const upkeepOfOne = numArg(shed ? state.groomerUpkeep : state.pumpUpkeep, Unit.MoneyPerMonth);
  return (
    <>
      <InfoLine sub label={t(shed ? HUB_LOC.opsGroomers : HUB_LOC.opsPumps)}
        value={<LocText entry={HUB_FMT.opsCount} args={{ N: n(r.units), MAX: n(OPS_UNITS_MAX) }} />}
        tip={shed
          ? <LocText entry={HUB_FMT.opsGroomerTip} args={{ AREA: areaArg(GROOMER_HA, imperial), COST: upkeepOfOne }} />
          : <LocText entry={HUB_FMT.opsPumpTip} args={{ AREA: areaArg(PUMP_HA, imperial), TEMP: temp(PUMP_TEMP_C), COST: upkeepOfOne }} />} />
      {/* one more brings nothing to a building that does not work */}
      {r.units < OPS_UNITS_MAX && r.state === BUILDING_STATE.Open && (
        <div className={cx(styles.board, styles.boardSub)}>
          <BuyRow price={price} off={!canBuy} onBuy={() => hubTriggers.operationsUnits(r.building, true)}
            what={shed ? <LocText entry={HUB_FMT.opsMoreGroomed} args={{ AREA: areaArg(GROOMER_HA, imperial) }} />
              : <LocText entry={HUB_FMT.opsMoreSnow} args={{ AREA: areaArg(pumpKnown(state.gunSeason, area) && area ? area.pumpEachHa : PUMP_HA, imperial) }} />}
            tip={shed ? <LocText entry={HUB_FMT.opsBuyGroomerTip} args={{ PRICE: price, COST: upkeepOfOne }} /> : <LocText entry={HUB_FMT.opsBuyPumpTip} args={{ PRICE: price, COST: upkeepOfOne }} />} />
        </div>
      )}
      {!state.needed
        ? <InfoLine sub label={t(HUB_LOC.opsNeeded)} value={monthName(state.startMonth, t)} />
        : works && area && (shed ? <ShedWork area={area} open={state.open} units={r.units} t={t} /> : <PumpWork area={area} season={state.gunSeason} units={r.units} t={t} />)}
      <InfoLine sub label={t(HUB_LOC.liftCost)} value={<Num value={r.monthly} unit={Unit.MoneyPerMonth} />} />
      <CardButtons>
        <Button focusKey={FOCUS_DISABLED} variant="flat" className={styles.segButton} disabled={r.units <= 1}
          onSelect={() => hubTriggers.operationsUnits(r.building, false)}>
          <LocText entry={HUB_FMT.opsSell} args={{ COST: money(shed ? state.groomerSell : state.pumpSell) }} />
        </Button>
      </CardButtons>
    </>
  );
}

function ShedWork({ area, open, units, t }: { area: OperationsArea; open: boolean; units: number; t: Translate }): JSX.Element {
  const imperial = useUnits().lengthImperial;
  if (!open) return <div className={styles.opsNote}>{t(HUB_LOC.runGroomedSeason)}</div>;
  const all = area.sheds > 1 && t(HUB_LOC.opsAreaTip);
  return (
    <>
      <InfoLine sub label={t(HUB_LOC.opsTonight)} tip={all || undefined}
        value={<LocText entry={HUB_FMT.opsCount} args={{ N: areaArg(area.groomHa, imperial), MAX: areaArg(Math.max(area.groomCanHa, area.groomHa), imperial) }} />} />
      <InfoLine sub label={t(HUB_LOC.opsTrails)} value={numArg(area.trails, Unit.Integer)} tip={all || undefined} />
      <InfoLine sub label={t(HUB_LOC.opsMissed)} value={numArg(area.missed, Unit.Integer)}
        tip={area.missed > 0 && units < OPS_UNITS_MAX ? t(HUB_LOC.opsMissedLever) : undefined} />
    </>
  );
}

/** C# read the air at the pump house. Out of season and too warm, the reference stands for it. */
function pumpKnown(season: boolean, area: OperationsArea | null): boolean {
  return !!area && season && area.pumpEachHa > 0 && area.airC <= PUMP_STOP_C;
}

function PumpWork({ area, season, units, t }: { area: OperationsArea; season: boolean; units: number; t: Translate }): JSX.Element {
  const imperial = useUnits().lengthImperial;
  const temp = (c: number): JSX.Element | string => numArg(c, Unit.Temperature, false, false);
  const known = pumpKnown(season, area);
  return (
    <>
      {area.order.length === 0 && area.gunsCost < 0 && <div className={styles.opsNote}>{t(HUB_LOC.opsNoGuns)}</div>}
      {season ? (
        <InfoLine sub label={t(HUB_LOC.opsSnowNow)}
          value={<LocText entry={HUB_FMT.opsCount} args={{ N: areaArg(area.pumpHa, imperial), MAX: areaArg(Math.max(area.pumpCanHa, area.pumpHa), imperial) }} />}
          tip={<TipLines lines={[area.pumpHouses > 1 && t(HUB_LOC.opsAreaPumpTip), area.pumpWantHa > area.pumpCanHa && units < OPS_UNITS_MAX && t(HUB_LOC.opsPumpLever)]} />} />
      ) : <div className={styles.opsNote}>{t(HUB_LOC.runGunsSeason)}</div>}
      <InfoLine sub label={<LocText entry={HUB_FMT.opsPumpEach} args={{ TEMP: temp(known ? area.airC : PUMP_TEMP_C) }} />}
        value={areaArg(known ? area.pumpEachHa : PUMP_HA, imperial)}
        tip={<LocText entry={HUB_FMT.opsColdTip} args={{ WARM: areaArg(pumpHaAt(PUMP_WARM), imperial), WARMTEMP: temp(PUMP_WARM),
          COLD: areaArg(pumpHaAt(PUMP_COLD), imperial), COLDTEMP: temp(PUMP_COLD) }} />} />
    </>
  );
}

/** Before the player pays for snow guns: how much of the ski area would have them, and what its pumps feed. */
export function PumpFeedLine({ feed }: { feed: Pick<OperationsArea, "gunsHa" | "feedHa" | "feedC" | "feedOff"> }): JSX.Element {
  const imperial = useUnits().lengthImperial;
  if (feed.feedOff) return <LocText entry={HUB_FMT.opsFeedOff} args={{ AREA: areaArg(feed.gunsHa, imperial) }} />;
  return <LocText entry={HUB_FMT.opsFeed} args={{ AREA: areaArg(feed.gunsHa, imperial), CAN: areaArg(feed.feedHa, imperial), TEMP: numArg(feed.feedC, Unit.Temperature, false, false) }} />;
}

/** Under the pump house's row, also with its fold closed: the trails without snow guns, and the button that adds them for the price it names. The
 *  first click arms and the second one buys, as on the trash button: no Undo stands next to it. The view remounts it when the price changes. */
export function GunlessLine({ area, offer, t }: { area: OperationsArea; offer: { trails: readonly RunRow[]; none: boolean }; t: Translate }): JSX.Element {
  const [armed, setArmed] = useState(false);
  useResetAfter(armed, () => setArmed(false), 4000);
  const { trails, none } = offer;
  const more = trails.length - LOSS_NAMES_MAX;
  const count = area.gunless.length;
  // one element, so the pager never parts the button from its line
  return (
    <div>
      <div className={styles.opsNote}>{none ? t(HUB_LOC.opsNoGuns) : count === 1 ? t(HUB_LOC.opsNoGunsOne)
        : <LocText entry={HUB_FMT.opsNoGunsSome} args={{ N: numArg(count, Unit.Integer) }} />}</div>
      <div className={styles.opsActions}>
        <Tip tip={<TipLines lines={[
          <PumpFeedLine key="feed" feed={area} />,
          area.gunlessClosed > 0 && <LocText key="closed" entry={HUB_FMT.opsGunsClosed} args={{ N: numArg(area.gunlessClosed, Unit.Integer) }} />,
          ...trails.slice(0, LOSS_NAMES_MAX).map((r) => runTitle(r, t)),
          more > 0 && <LocText key="more" entry={HUB_FMT.opsGuestLossMore} args={{ N: numArg(more, Unit.Integer) }} />,
        ]} />}>
          <Button focusKey={FOCUS_DISABLED} variant="flat" className={cx(styles.segButton, armed && styles.buttonOn)} disabled={!area.canBuyGuns}
            onSelect={() => {
              const buys = armed || area.gunsCost === 0;   // nothing to confirm when it is free
              setArmed(!buys);
              if (buys) hubTriggers.addAreaGuns(area.sign);
            }}>
            {armed ? <LocText entry={HUB_FMT.opsConfirm} args={{ COST: numArg(area.gunsCost, Unit.Money) }} />
              : area.gunsCost === 0 ? t(HUB_LOC.opsAddGunsFree)
              : <LocText entry={HUB_FMT.opsAddGuns} args={{ COST: numArg(area.gunsCost, Unit.Money) }} />}
          </Button>
        </Tip>
      </div>
    </div>
  );
}

/** What missed grooming costs the area in guests. It stands under the building rows, so a ski area without a shed shows it too; the
 *  tooltip names the trails, the dearest first. */
export function GuestLossLine({ area, runs, t }: { area: OperationsArea; runs: readonly RunRow[]; t: Translate }): JSX.Element {
  const byId = new Map(runs.map((r) => [entityId(r.entity), r]));
  const names = area.costing.map((e) => byId.get(entityId(e))).filter((r): r is RunRow => !!r).map((r) => runTitle(r, t));
  const more = names.length - LOSS_NAMES_MAX;
  return (
    <InfoLine label={t(HUB_LOC.opsGuestLoss)} value={numArg(area.guestLossPct, Unit.Percentage)}
      tip={<TipLines lines={[
        t(HUB_LOC.opsGuestLossTip),
        ...names.slice(0, LOSS_NAMES_MAX),
        more > 0 && <LocText key="more" entry={HUB_FMT.opsGuestLossMore} args={{ N: numArg(more, Unit.Integer) }} />,
      ]} />} />
  );
}

const ORDER_WORD: Readonly<Record<OrderWord, LocEntry>> = {
  making: HUB_LOC.opsWordMaking, waiting: HUB_LOC.opsWordWaiting, done: HUB_LOC.opsWordDone, warm: HUB_LOC.opsWordWarm, off: HUB_LOC.opsWordOff,
};

function MoveButton({ step, off, trail, t }: { step: number; off: boolean; trail: Entity; t: Translate }): JSX.Element {
  const first = step === SNOW_ORDER_STEP.First;
  const glyph = <Glyph src={step === SNOW_ORDER_STEP.Later ? "Media/Glyphs/ThickStrokeArrowDown.svg" : "Media/Glyphs/ThickStrokeArrowUp.svg"} className={styles.rowToggleGlyph} />;
  const face = first ? <div className={styles.orderFirst}><div className={styles.orderFirstBar} />{glyph}</div> : glyph;   // the arrow under a bar
  if (off) return <div className={cx(styles.rowToggle, styles.rowToggleOff)}>{face}</div>;
  return (
    <Tip tip={t(first ? HUB_LOC.opsFirst : step === SNOW_ORDER_STEP.Earlier ? HUB_LOC.opsUp : HUB_LOC.opsDown)}>
      <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.rowToggle }} onSelect={() => hubTriggers.snowOrderMove(trail, step)}>{face}</Button>
    </Tip>
  );
}

/** The ski area's snowmaking order: every trail with snow guns, what its guns do now, and the buttons that move it. */
export function SnowOrderFold({ area, runs, live, t }: { area: OperationsArea; runs: readonly RunRow[]; live: ReadonlyMap<string, RunLive>; t: Translate }): JSX.Element {
  const folds = useValue(folds$);
  const last = useValue(foldLast$) === VIEW + "|" + ORDER_FOLD;
  const open = isFoldOpen(folds, VIEW, ORDER_FOLD);
  const words = ORDER_WORDS.map((w) => t(ORDER_WORD[w]));
  const byId = new Map(runs.map((r) => [entityId(r.entity), r]));
  const rows = area.order.filter((e) => byId.has(entityId(e)));
  return (
    <>
      <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.infoLine, styles.foldRow, open && styles.foldRowOpen, last && styles.foldRowLast) }}
        selectSound={CLICK_SOUND.fold} onSelect={() => toggleFold(VIEW, ORDER_FOLD)}>
        <Glyph src={open ? GLYPH_FOLD_OPEN : GLYPH_FOLD_CLOSED} className={styles.foldMark} />
        <div className={cx(styles.glyphCard, styles.bldIcon)}>
          <Glyph src={TRAIL_TOGGLE_GLYPH.guns} className={styles.glyphCardGlyph} />
        </div>
        <div className={styles.infoLabel}>{t(HUB_LOC.opsOrder)}</div>
        <div className={styles.infoValue}>{numArg(rows.length, Unit.Integer)}</div>
      </Button>
      {open && <div className={styles.opsNote}>{t(HUB_LOC.opsOrderNote)}</div>}
      {open && rows.map((e, i) => {
        const id = entityId(e);
        const row = byId.get(id) as RunRow;
        const l = live.get(id);
        const word = orderWord(l);
        const name = runTitle(row, t);
        return (
          <div key={id} className={cx(styles.infoLine, styles.infoSub)}>
            <Tip tip={<TipLines lines={[name, l && gunLineOf(l, t)]} />}>
              <div className={styles.orderMain}>
                <BandMarker band={row.band} gradePct={row.gradePct} catTrack={isCatTrackRow(row)} />
                <div className={cx(styles.lodgeNameLabel, styles.orderName)}>{name}</div>
                <StableWidth samples={words} align="end" className={cx(styles.bldWord, word !== "making" && styles.flagTextDim)}>{t(ORDER_WORD[word])}</StableWidth>
              </div>
            </Tip>
            <div className={styles.orderMoves}>
              <MoveButton step={SNOW_ORDER_STEP.First} off={i === 0} trail={e} t={t} />
              <MoveButton step={SNOW_ORDER_STEP.Earlier} off={i === 0} trail={e} t={t} />
              <MoveButton step={SNOW_ORDER_STEP.Later} off={i === rows.length - 1} trail={e} t={t} />
            </div>
          </div>
        );
      })}
    </>
  );
}
