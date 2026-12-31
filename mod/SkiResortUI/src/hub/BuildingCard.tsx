/*
 * src/hub/BuildingCard.tsx - the one card beside the game's selected-info panel for a building of a ski area: what it does, now, what it costs,
 * what helps. It is always mounted at the "Game" hook, so it reads only buildingCard$, never a panel binding.
 * C# picks the lines (ResortCardRules) and sends each as a fact with up to three numbers; CARD_LINE holds its words and units. The card
 * decides nothing. A fact this build does not know draws no line.
 * Engine notes: EngineNotes/SkiMergeSystem.md
 */
import { useState } from "react";
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import { CARD_ACTION, CARD_FACT, CARD_KIND, CARD_SLOT, CARD_WHY, buildingCard$, entityId, hubTriggers } from "../bindings";
import type { BuildItemId, BuildingCardLine, BuildingCardState, MergeOverlayState } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import styles from "./hub.module.scss";
import { hintEntry, nameEntry } from "./buildTiles";
import { BusClock, BusSlowHome, BusStuck, BusWhy, NextBus } from "./BusStop";
import { RULE_DIST_M } from "./hubRules";
import { BUILDING_WORD, HUB_FMT, HUB_LOC, LODGE_TIER } from "./hubText";
import { InfoLine, LocText, Num, Tip, TipLines, areaArg, cx, numArg, ofTotal, useResetAfter, useUnits } from "./parts";
import { SideCard } from "./SideCard";
import { NEED_NAME, StarLine } from "./StarLine";
import { areaHa } from "./units";

/** SkiCatalog.Lodges order: tier index -> its build item id (the LODGE_TIER word). */
export const MERGE_TIER_ITEM: readonly BuildItemId[] = ["lodge", "lodgeHut", "lodgeMid", "lodgeSummit", "lodgeGrand"];

/** MergeRules.State -> its word. */
export const MERGE_STATE: readonly LocEntry[] = [
  HUB_LOC.mergeStateCounted, HUB_LOC.mergeStateNoArea, HUB_LOC.mergeStateTooFar, HUB_LOC.mergeStateAssetMissing,
  BUILDING_WORD.off, BUILDING_WORD.destroyed, HUB_LOC.mergeStateUnknown,
];

const TITLE: Readonly<Record<number, LocEntry>> = {
  [CARD_KIND.Hotel]: HUB_LOC.cardTitleHotel,
  [CARD_KIND.CanBeLodge]: HUB_LOC.mergeOverlay,
  [CARD_KIND.UsedAsLodge]: HUB_LOC.cardTitleUsed,
  [CARD_KIND.CannotBeLodge]: HUB_LOC.mergeOverlay,
};

/** The four headings, in the order they stand. The two cards of "Use as lodge" draw none: each of their lines names itself. */
const SLOTS: readonly (readonly [number, LocEntry])[] = [
  [CARD_SLOT.Does, HUB_LOC.cardSlotDoes], [CARD_SLOT.Now, HUB_LOC.cardSlotNow], [CARD_SLOT.Costs, HUB_LOC.cardSlotCosts], [CARD_SLOT.Helps, HUB_LOC.cardSlotHelps],
];

const noHeadings = (kind: number): boolean => kind === CARD_KIND.CanBeLodge || kind === CARD_KIND.UsedAsLodge;

type Line = (l: BuildingCardLine, t: Translate, card: BuildingCardState, imperial: boolean) => JSX.Element | string | null;
const plain = (entry: LocEntry): Line => (_l, t) => t(entry);
const int = (n: number): JSX.Element | string => numArg(n, Unit.Integer);
const meters = (n: number): JSX.Element | string => numArg(n, Unit.Length);
/** A name with its value at the right end, and what a player needs only once in its tooltip. */
const row = (name: LocEntry, value: (l: BuildingCardLine, imperial: boolean) => JSX.Element | string, tip?: LocEntry): Line => function CardRow(l, t, _card, imperial) {
  return (
    <Tip tip={tip && t(tip)}>
      <div className={styles.cardFact}>
        <div className={styles.cardFactName}>{t(name)}</div>
        <div className={styles.cardFactValue}>{value(l, imperial)}</div>
      </div>
    </Tip>
  );
};
const count = (l: BuildingCardLine): JSX.Element | string => int(l.a);
const aOfB = (l: BuildingCardLine): JSX.Element => ofTotal(int(l.a), int(l.b));
/** Two areas in tenths of a hectare. The unit stands once, after the second. */
const ofArea = (l: BuildingCardLine, imperial: boolean): JSX.Element => ofTotal(numArg(areaHa(l.a / 10, imperial), Unit.FloatSingleFraction), areaArg(l.b / 10, imperial));
const tierName = (tier: number, t: Translate): string => {
  const entry = LODGE_TIER[MERGE_TIER_ITEM[tier]];
  return entry ? t(entry) : "";
};

/** BUILDING_STATE -> its word (an open building draws none). */
const STATE: readonly LocEntry[] = [BUILDING_WORD.open, BUILDING_WORD.closed, BUILDING_WORD.off, BUILDING_WORD.destroyed, BUILDING_WORD.notCounted];

const purpose: Line = (_l, t, card) => {
  const entry = card.item !== "" ? hintEntry(card.item) : null;
  return entry && t(entry);
};

const WHY: Readonly<Record<number, LocEntry>> = {
  [CARD_WHY.Zoned]: HUB_LOC.cardWhyKind,
  [CARD_WHY.TooSmall]: HUB_LOC.mergeLegendTooSmall,
  [CARD_WHY.Industry]: HUB_LOC.cardWhyKind,
  [CARD_WHY.Service]: HUB_LOC.cardWhyKind,
  [CARD_WHY.PartOfOther]: HUB_LOC.cardWhyKind,
  [CARD_WHY.Damaged]: HUB_LOC.cardWhyDamaged,
};

const why: Line = (l, t) => {
  if (l.a === CARD_WHY.TooFar || l.a === CARD_WHY.NoTrails) return <LocText entry={HUB_FMT.mergeWarnNoGeometry} args={{ M: meters(l.b) }} />;
  return WHY[l.a] ? t(WHY[l.a]) : null;
};

/** Two rows: the size word and the skiers a day. A building used as a lodge says in the tooltip that nobody arrives there. */
const lodgeSize: Line = (l, t, card, imperial) => (
  <>
    {row(HUB_LOC.mergeCardTier, () => tierName(l.a, t))(l, t, card, imperial)}
    {row(HUB_LOC.cardCapacity, () => int(l.b), card.lines.some((x) => x.fact === CARD_FACT.GuestsElsewhere) ? HUB_LOC.cardGuestsElsewhere : undefined)(l, t, card, imperial)}
  </>
);

/** CARD_FACT -> its line. GuestsElsewhere is the tooltip of LodgeSize. Restart and NoRestart are the Stop button's tooltip; HotelNoWalk (a used hotel no lodge can be walked to from) draws no line, and no card has BusLodges or NeedsBusLine. */
const CARD_LINE: Readonly<Record<number, Line>> = {
  [CARD_FACT.HotelWalk]: row(HUB_LOC.cardHotelWalk, (l) => meters(l.a)),
  [CARD_FACT.HotelRooms]: row(HUB_LOC.cardRooms, aOfB),
  [CARD_FACT.HotelSkiing]: row(HUB_LOC.cardGuestsSkiing, aOfB),
  [CARD_FACT.HotelFree]: plain(HUB_LOC.cardHotelFree),
  [CARD_FACT.HotelFull]: plain(HUB_LOC.cardHotelFull),
  [CARD_FACT.HotelRoomsFree]: plain(HUB_LOC.cardHotelRoomsFree),
  [CARD_FACT.LodgeSize]: lodgeSize,
  [CARD_FACT.AttractionThen]: row(HUB_LOC.cardAttraction, (l) => <LocText entry={HUB_FMT.cardAttractionThen} args={{ A: int(l.a), B: int(l.b) }} />),
  [CARD_FACT.LodgeState]: (l, t) => (l.a > 0 && MERGE_STATE[l.a] ? t(MERGE_STATE[l.a]) : null),   // 0 = it counts: the title says so
  [CARD_FACT.SizeLowered]: plain(HUB_LOC.cardSizeLowered),
  [CARD_FACT.OncePrice]: row(HUB_LOC.cardPrice, (l) => numArg(l.a, Unit.Money)),
  [CARD_FACT.MonthlyFee]: row(HUB_LOC.mergeCardMonthly, (l) => numArg(l.a, Unit.MoneyPerMonth), HUB_LOC.cardFeeTip),
  [CARD_FACT.NoFeeNow]: row(HUB_LOC.mergeCardMonthly, () => numArg(0, Unit.MoneyPerMonth), HUB_LOC.cardFeeTip),
  [CARD_FACT.NoMoney]: plain(HUB_LOC.mergeCardNoMoney),
  [CARD_FACT.CannotWhy]: why,
  [CARD_FACT.Purpose]: purpose,
  [CARD_FACT.OwnState]: (l, t) => (STATE[l.a] ? t(STATE[l.a]) : null),
  [CARD_FACT.Upkeep]: row(HUB_LOC.cardUpkeep, (l) => numArg(l.a, Unit.MoneyPerMonth)),
  [CARD_FACT.Seats]: row(HUB_LOC.cardSeats, aOfB),
  [CARD_FACT.CarSpaces]: row(HUB_LOC.cardCars, count),
  [CARD_FACT.AreaJobs]: row(HUB_LOC.staffCardArea, count),
  [CARD_FACT.NeedsParking]: plain(HUB_LOC.cardAddParking),
  [CARD_FACT.NeedsSeats]: plain(HUB_LOC.cardAddLodge),
  [CARD_FACT.Lessons]: row(HUB_LOC.cardLessons, count),
  [CARD_FACT.HaInUse]: row(HUB_LOC.cardInUse, ofArea),
  [CARD_FACT.NeedsPatrol]: plain(HUB_LOC.cardAddPatrol),
  [CARD_FACT.NeedsGroomer]: plain(HUB_LOC.cardAddGroomer),
  [CARD_FACT.NeedsPump]: plain(HUB_LOC.cardAddPump),
  [CARD_FACT.TrailsMissed]: row(HUB_LOC.cardMissed, count),
  [CARD_FACT.CannonTrails]: row(HUB_LOC.cardCannonTrails, count),
  [CARD_FACT.CannonShots]: row(HUB_LOC.cardCannonShots, count),
  [CARD_FACT.CannonGas]: (l) => <LocText entry={HUB_FMT.cardCannonGas} args={{ COST: numArg(l.a, Unit.Money) }} />,
  [CARD_FACT.CannonNoZone]: (l) => <LocText entry={HUB_FMT.cardCannonNoZone} args={{ M: meters(l.a) }} />,
  [CARD_FACT.CannonTooLow]: plain(HUB_LOC.cannonTooLow),
  [CARD_FACT.CannonTaken]: plain(HUB_LOC.cannonTaken),
  [CARD_FACT.BusCount]: row(HUB_LOC.busCount, aOfB),
  [CARD_FACT.BusNext]: row(HUB_LOC.busNext, (l) => <NextBus min={l.a} day={l.b} />),
  [CARD_FACT.BusNextHome]: row(HUB_LOC.busNextHome, (l) => <NextBus min={l.a} day={l.b} />),
  [CARD_FACT.BusFree]: row(HUB_LOC.busFree, count),
  [CARD_FACT.BusLastHome]: row(HUB_LOC.busLast, (l) => <BusClock min={l.a} />),
  [CARD_FACT.BusOnBoard]: row(HUB_LOC.busOnBoard, aOfB),
  [CARD_FACT.BusBrought]: row(HUB_LOC.busBrought, count),
  [CARD_FACT.BusCars]: row(HUB_LOC.busCars, count),
  [CARD_FACT.BusSpaces]: row(HUB_LOC.busSpaces, count),
  [CARD_FACT.NeedsBusParking]: () => <LocText entry={HUB_FMT.busParkingTip} args={{ DIST: numArg(RULE_DIST_M.busParking, Unit.Length) }} />,
  [CARD_FACT.BusNoSeat]: row(HUB_LOC.busNoSeat, count),
  [CARD_FACT.BusMonthly]: row(HUB_LOC.busMonthly, (l) => numArg(l.a, Unit.MoneyPerMonth)),
  [CARD_FACT.NeedsBus]: plain(HUB_LOC.cardAddBus),
  [CARD_FACT.NoBusWhy]: (l) => <BusWhy why={l.a} month={l.b} />,
  [CARD_FACT.BusStuck]: (l) => <BusStuck n={l.a} of={l.b} />,
  [CARD_FACT.BusSlowHome]: (l) => <BusSlowHome hours={l.a} />,
  [CARD_FACT.BusShared]: plain(HUB_LOC.cardBusShared),
  [CARD_FACT.BusOneTrip]: plain(HUB_LOC.cardBusOneTrip),
  [CARD_FACT.BusRouteStops]: row(HUB_LOC.busRouteStops, count),
  [CARD_FACT.BusFromStops]: row(HUB_LOC.busFromStops, count),
  [CARD_FACT.StarNeed]: (l) => (NEED_NAME[l.a % 100] ? <StarLine kind={l.a % 100} now={l.b} goal={l.c} star={Math.floor(l.a / 100)} /> : null),
};

/** A line in the caution color: something keeps the building from working or the button off. */
function isWarning(l: BuildingCardLine): boolean {
  return l.fact === CARD_FACT.NoMoney || l.fact === CARD_FACT.CannotWhy || l.fact === CARD_FACT.OwnState || l.fact === CARD_FACT.NoBusWhy || l.fact === CARD_FACT.BusStuck || l.fact === CARD_FACT.BusSlowHome || (l.fact === CARD_FACT.LodgeState && l.a > 0 && l.a < 6);
}

/** Unmerge gives no money back, so the first click arms it and the second one ends the lodge. */
function CardButton({ card, t }: { card: BuildingCardState; t: Translate }): JSX.Element | null {
  const [armed, setArmed] = useState(false);
  useResetAfter(armed, () => setArmed(false), 4000);
  if (card.action === CARD_ACTION.None) return null;
  const stop = card.action === CARD_ACTION.Stop;
  const again = card.lines.find((l) => l.fact === CARD_FACT.Restart);
  const never = card.lines.some((l) => l.fact === CARD_FACT.NoRestart);
  const button = (
    <Button focusKey={FOCUS_DISABLED} variant="flat" className={cx(styles.actionButton, styles.fitText, armed && styles.deleteArmed)} disabled={!stop && !card.payable}
      onSelect={() => {
        if (!stop) hubTriggers.makeLodge(card.building);
        else if (armed) hubTriggers.stopLodge(card.building);
        setArmed(stop && !armed);
      }}>
      {t(!stop ? HUB_LOC.mergeOverlay : armed ? HUB_LOC.cardStopAgain : HUB_LOC.cardStop)}
    </Button>
  );
  return (
    <div className={styles.mergeActions}>
      {!stop ? button : (
        <Tip tip={<TipLines lines={[t(HUB_LOC.cardStopTip),
          again && <LocText key="again" entry={HUB_FMT.cardRestart} args={{ COST: numArg(again.a, Unit.Money) }} />,
          never && t(HUB_LOC.cardNoRestart)]} />}>
          {button}
        </Tip>
      )}
    </div>
  );
}

export function BuildingCard(): JSX.Element | null {
  const t = useT();
  const card = useValue(buildingCard$);
  const imperial = useUnits().lengthImperial;
  const title = card.kind === CARD_KIND.Own && card.item !== "" ? nameEntry(card.item) : TITLE[card.kind];
  if (!title) return null;
  return (
    <SideCard className={styles.mergeCard} minRem={[300, 120]}>
      <div className={styles.busCardTitle}>{t(title)}</div>
      {card.area !== "" && <InfoLine label={t(HUB_LOC.resortCaption)} value={card.area} />}
      {SLOTS.map(([slot, heading]) => {
        const lines = card.lines.map((l) => ({ l, text: l.slot === slot ? CARD_LINE[l.fact]?.(l, t, card, imperial) ?? null : null })).filter((x) => x.text !== null);
        return lines.length === 0 ? null : (
          <div key={slot} className={styles.cardSlot}>
            {!noHeadings(card.kind) && <div className={styles.cardSlotName}>{t(heading)}</div>}
            <div className={styles.cardSlotLines}>
              {lines.map(({ l, text }) => <div key={l.fact} className={cx(styles.cardLine, isWarning(l) && styles.cardLineWarn)}>{text}</div>)}
            </div>
          </div>
        );
      })}
      <CardButton key={`${entityId(card.building)}|${card.action}`} card={card} t={t} />
    </SideCard>
  );
}

/** The legend of the outlines while the tile "Use as lodge" is on: a swatch, its count and its word. Host divs only (no Tip inside): it
 *  sits in the Build strip's status line. */
export function MergeLegend({ overlay, t }: { overlay: MergeOverlayState | null | undefined; t: Translate }): JSX.Element {
  const item = (swatch: string, n: number, label: string, next: boolean): JSX.Element => (
    <div className={cx(styles.mergeLegendItem, next && styles.mergeLegendItemNext)}>
      <div className={cx(styles.mergeSwatch, swatch)} />
      <div className={styles.mergeLegendCount}><Num value={n} unit={Unit.Integer} /></div>
      <div className={styles.mergeLegendLabel}>{label}</div>
    </div>
  );
  return (
    <div className={styles.mergeLegend}>
      {item(styles.mergeSwatchFits, overlay?.allowed ?? 0, t(HUB_LOC.mergeLegendFits), false)}
      {item(styles.mergeSwatchHotel, overlay?.hotels ?? 0, t(HUB_LOC.mergeLegendHotel), true)}
      {item(styles.mergeSwatchTooSmall, overlay?.tooSmall ?? 0, t(HUB_LOC.mergeLegendTooSmall), true)}
    </div>
  );
}
