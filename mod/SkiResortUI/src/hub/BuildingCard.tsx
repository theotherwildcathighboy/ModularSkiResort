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
import { HUB_FMT, HUB_LOC, LODGE_TIER } from "./hubText";
import { InfoLine, LocText, Num, Tip, TipLines, cx, numArg, useResetAfter } from "./parts";
import { SideCard } from "./SideCard";

/** SkiCatalog.Lodges order: tier index -> its build item id (the LODGE_TIER word). */
export const MERGE_TIER_ITEM: readonly BuildItemId[] = ["lodge", "lodgeHut", "lodgeMid", "lodgeSummit", "lodgeGrand"];

/** MergeRules.State -> its word. */
export const MERGE_STATE: readonly LocEntry[] = [
  HUB_LOC.mergeStateCounted, HUB_LOC.mergeStateNoArea, HUB_LOC.mergeStateTooFar, HUB_LOC.mergeStateAssetMissing,
  HUB_LOC.mergeStateInactive, HUB_LOC.mergeStateDestroyed, HUB_LOC.mergeStateUnknown,
];

const TITLE: Readonly<Record<number, LocEntry>> = {
  [CARD_KIND.Hotel]: HUB_LOC.cardTitleHotel,
  [CARD_KIND.CanBeLodge]: HUB_LOC.mergeOverlay,
  [CARD_KIND.UsedAsLodge]: HUB_LOC.cardTitleUsed,
  [CARD_KIND.CannotBeLodge]: HUB_LOC.mergeOverlay,
};

/** The four headings, in the order they stand. */
const SLOTS: readonly (readonly [number, LocEntry])[] = [
  [CARD_SLOT.Does, HUB_LOC.cardSlotDoes], [CARD_SLOT.Now, HUB_LOC.cardSlotNow], [CARD_SLOT.Costs, HUB_LOC.cardSlotCosts], [CARD_SLOT.Helps, HUB_LOC.cardSlotHelps],
];

type Line = (l: BuildingCardLine, t: Translate) => JSX.Element | string | null;
const plain = (entry: LocEntry): Line => (_l, t) => t(entry);
const int = (n: number): JSX.Element | string => numArg(n, Unit.Integer);
const meters = (n: number): JSX.Element | string => numArg(n, Unit.Length);
const tierName = (tier: number, t: Translate): string => {
  const entry = LODGE_TIER[MERGE_TIER_ITEM[tier]];
  return entry ? t(entry) : "";
};

const WHY: Readonly<Record<number, LocEntry>> = {
  [CARD_WHY.Zoned]: HUB_LOC.cardWhyKind,
  [CARD_WHY.TooSmall]: HUB_LOC.cardWhyTooSmall,
  [CARD_WHY.Industry]: HUB_LOC.cardWhyKind,
  [CARD_WHY.Service]: HUB_LOC.cardWhyKind,
  [CARD_WHY.PartOfOther]: HUB_LOC.cardWhyKind,
  [CARD_WHY.Damaged]: HUB_LOC.cardWhyDamaged,
};

const why: Line = (l, t) => {
  if (l.a === CARD_WHY.TooFar || l.a === CARD_WHY.NoTrails) return <LocText entry={HUB_FMT.mergeWarnNoGeometry} args={{ M: meters(l.b) }} />;
  return WHY[l.a] ? t(WHY[l.a]) : null;
};

/** CARD_FACT -> its line. Restart is the Stop button's tooltip; HotelNoWalk (a used hotel no lodge can be walked to from) draws no line. */
const CARD_LINE: Readonly<Record<number, Line>> = {
  [CARD_FACT.HotelWalk]: (l) => <LocText entry={HUB_FMT.cardHotelWalk} args={{ M: meters(l.a) }} />,
  [CARD_FACT.HotelRooms]: (l) => <LocText entry={HUB_FMT.hotelsRooms} args={{ N: int(l.a), TOTAL: int(l.b) }} />,
  [CARD_FACT.HotelSkiing]: (l) => <LocText entry={HUB_FMT.cardHotelSkiing} args={{ N: int(l.a), TOTAL: int(l.b) }} />,
  [CARD_FACT.HotelFree]: plain(HUB_LOC.cardHotelFree),
  [CARD_FACT.HotelFull]: (l) => <LocText entry={HUB_FMT.cardHotelFull} args={{ M: meters(l.a) }} />,
  [CARD_FACT.HotelRoomsFree]: plain(HUB_LOC.cardHotelRoomsFree),
  [CARD_FACT.LodgeSize]: (l, t) => <LocText entry={HUB_FMT.cardLodgeSize} args={{ TIER: tierName(l.a, t), N: int(l.b) }} />,
  [CARD_FACT.GuestsElsewhere]: plain(HUB_LOC.cardGuestsElsewhere),
  [CARD_FACT.AttractionThen]: (l) => <LocText entry={HUB_FMT.cardAttractionThen} args={{ A: int(l.a), B: int(l.b) }} />,
  [CARD_FACT.LodgeState]: (l, t) => (MERGE_STATE[l.a] ? t(MERGE_STATE[l.a]) : null),
  [CARD_FACT.SizeLowered]: plain(HUB_LOC.cardSizeLowered),
  [CARD_FACT.OncePrice]: (l) => <LocText entry={HUB_FMT.cardOncePrice} args={{ COST: numArg(l.a, Unit.Money) }} />,
  [CARD_FACT.MonthlyFee]: (l) => <LocText entry={HUB_FMT.cardMonthlyFee} args={{ COST: numArg(l.a, Unit.MoneyPerMonth) }} />,
  [CARD_FACT.NoFeeNow]: plain(HUB_LOC.cardNoFeeNow),
  [CARD_FACT.NoMoney]: plain(HUB_LOC.mergeCardNoMoney),
  [CARD_FACT.CannotWhy]: why,
};

/** A line in the caution color: something keeps the building from working or the button off. */
function isWarning(l: BuildingCardLine): boolean {
  return l.fact === CARD_FACT.NoMoney || l.fact === CARD_FACT.CannotWhy || (l.fact === CARD_FACT.LodgeState && l.a > 0 && l.a < 6);
}

/** Stop gives no money back, so the first click arms it and the second one stops. */
function CardButton({ card, t }: { card: BuildingCardState; t: Translate }): JSX.Element | null {
  const [armed, setArmed] = useState(false);
  useResetAfter(armed, () => setArmed(false), 4000);
  if (card.action === CARD_ACTION.None) return null;
  const stop = card.action === CARD_ACTION.Stop;
  const again = card.lines.find((l) => l.fact === CARD_FACT.Restart);
  const button = (
    <Button focusKey={FOCUS_DISABLED} variant="flat" className={cx(styles.actionButton, styles.fitText, armed && styles.buttonOn)} disabled={!stop && !card.payable}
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
          again && <LocText key="again" entry={HUB_FMT.cardRestart} args={{ COST: numArg(again.a, Unit.Money), TIER: tierName(again.b, t) }} />]} />}>
          {button}
        </Tip>
      )}
    </div>
  );
}

export function BuildingCard(): JSX.Element | null {
  const t = useT();
  const card = useValue(buildingCard$);
  const title = TITLE[card.kind];
  if (!title) return null;
  return (
    <SideCard className={styles.mergeCard} minRem={[300, 120]}>
      <div className={styles.busCardTitle}>{t(title)}</div>
      {card.area !== "" && <InfoLine label={t(HUB_LOC.resortCaption)} value={card.area} />}
      {SLOTS.map(([slot, heading]) => {
        const lines = card.lines.map((l) => ({ l, text: l.slot === slot ? CARD_LINE[l.fact]?.(l, t) ?? null : null })).filter((x) => x.text !== null);
        return lines.length === 0 ? null : (
          <div key={slot} className={styles.cardSlot}>
            <div className={styles.cardSlotName}>{t(heading)}</div>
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
