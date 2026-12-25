/*
 * src/hub/SkierCard.tsx - the skier card beside the game's selected-info panel, for a selected citizen on a ski day: the level, what the
 * person does now, its lift rides, its ticket and its favorite trail. C# follows the citizen through the day (SkierCardRules.cs).
 * It is always mounted at the "Game" hook, so it reads only skierCard$, never a panel binding. At most four rows; a row that is not known is
 * left out, and rows come at the bottom only. A trail or lift name is a button that opens the hub on it; the rest of the card takes no click.
 * Engine notes: EngineNotes/SkiResortHubUISystem.md, Near HubContract, 138.
 */
import { useValue } from "cs2/api";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import { Button } from "cs2/ui";
import { NULL_ENTITY, RIDER_FLAG, SKIER_PLACE, hubTriggers, sameEntity, skierCard$ } from "../bindings";
import { useT } from "../l10n";
import styles from "./hub.module.scss";
import { HUB_FMT, HUB_LOC, SKIER_DOING_TEXT, SKIER_LEVEL, SKIER_TICKET_TEXT } from "./hubText";
import { BandMarker, InfoLine, LocText, cx, numArg } from "./parts";
import { SideCard } from "./SideCard";

function PlaceButton({ name, onSelect }: { name: string; onSelect: () => void }): JSX.Element {
  return (
    <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.skierCardPlace }} onSelect={onSelect}>
      <div className={styles.infoValueName}>{name}</div>
    </Button>
  );
}

export function SkierCard(): JSX.Element | null {
  const t = useT();
  const card = useValue(skierCard$);
  if (!card.shown) return null;
  const level = card.level | 0;
  const doing = SKIER_DOING_TEXT[card.doing];
  const ticket = SKIER_TICKET_TEXT[card.ticket];
  const place = card.placeName === "" ? undefined
    : card.placeKind === SKIER_PLACE.Trail ? <PlaceButton name={card.placeName} onSelect={() => hubTriggers.openTrail(card.place)} />
    : card.placeKind === SKIER_PLACE.Lift ? <PlaceButton name={card.placeName} onSelect={() => hubTriggers.openLift(card.place, card.placeTop)} />
    : <div className={styles.infoValueName}>{card.placeName}</div>;
  return (
    <SideCard className={styles.skierCard} minRem={[320, 380]}>
      <div className={cx(styles.busCardTitle, styles.snowCardTitle, styles.skierCardTitle)}>
        {level >= 0 && level < SKIER_LEVEL.length ? (
          <>
            <BandMarker band={level + 1} />
            <div>
              {(card.flags & RIDER_FLAG.Board) !== 0
                ? <LocText entry={HUB_FMT.riderBoard} args={{ LEVEL: t(SKIER_LEVEL[level]) }} />
                : <LocText entry={HUB_FMT.riderSkis} args={{ LEVEL: t(SKIER_LEVEL[level]) }} />}
            </div>
          </>
        ) : t(HUB_LOC.skierCardTitle)}
      </div>
      {doing && <InfoLine label={t(doing)} value={place} />}
      {card.rides > 0 && (
        <InfoLine
          label={t(card.whole ? HUB_LOC.skierCardRides : HUB_LOC.skierCardRidesLoad)}
          value={card.verticalM > 0
            ? card.rides === 1
              ? <LocText entry={HUB_FMT.skierCardRidesVerticalOne} args={{ VERTICAL: numArg(card.verticalM, Unit.Height) }} />
              : <LocText entry={HUB_FMT.skierCardRidesVertical} args={{ N: numArg(card.rides, Unit.Integer), VERTICAL: numArg(card.verticalM, Unit.Height) }} />
            : card.rides === 1
              ? t(HUB_LOC.skierCardRidesOnlyOne)
              : <LocText entry={HUB_FMT.skierCardRidesOnly} args={{ N: numArg(card.rides, Unit.Integer) }} />}
        />
      )}
      {(ticket || card.lesson) && (
        <InfoLine
          label={t(HUB_LOC.skierCardTicket)}
          value={ticket && card.lesson ? <LocText entry={HUB_FMT.skierCardTicketLesson} args={{ TICKET: t(ticket) }} /> : t(ticket ?? HUB_LOC.skierCardLesson)}
        />
      )}
      {card.favoriteName !== "" && !sameEntity(card.favorite, NULL_ENTITY) && (
        <InfoLine label={t(HUB_LOC.skierCardFavorite)} value={<PlaceButton name={card.favoriteName} onSelect={() => hubTriggers.openTrail(card.favorite)} />} />
      )}
    </SideCard>
  );
}
