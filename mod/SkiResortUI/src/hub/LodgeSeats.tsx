/*
 * src/hub/LodgeSeats.tsx - 1.1 T345b (contract 80, docs/research/1.1/T345-DESIGN.md): the Guests view's "Lodge seats" fold, directly above "Car spaces".
 * One row per active own lodge of the shown area, road lodges and roadless ones (a merged building has no row): the name (the car space rows' rule:
 * the player's name, else the building word, numbered while the area has two of that building), a fill bar of the people inside over the seats,
 * and "{N} of {SEATS}". The header's value is the same over all rows with a known count. Every number is vanilla's own (the lodge's info panel
 * and the district panel), read by C# inside the lunch share job. The tooltip: share full, skiers at lunch and other visitors, the fullest moment
 * of the resort day, visitors per month, the over-full facts and, on a roadless lodge, whether skiers lunch there (1.1 T351b, contract 82: a lift
 * station within reach, no station, or the lunch break off in Options; the header tip names that switch). A line whose number is -1 is
 * skipped. A row click flies to the lodge. Over full is a full bar, the value says it. Unknown people inside: "–" and an empty track.
 * Panel file (gate R11): GuestsView subscribes lodgeSeats$ and hands this its rows. The pure rules (bar parts, share, which tooltip lines) are hubRules.seat*.
 */
import { Unit, useLocalization } from "cs2/l10n";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { hubTriggers } from "../bindings";
import type { BuildItemId, LodgeSeatRow, ResortLive } from "../bindings";
import type { Translate } from "../l10n";
import { LUNCH_LINK_M, seatBarParts, seatOthers, seatPercent, seatTipParts, seatTotals, seatsLunchOff, todaySummer } from "./hubRules";
import { HUB_FMT, HUB_LOC, LODGE_BUILDING } from "./hubText";
import { FlexBar, LocText, StableWidth, Tip, TipLines, cx, numArg } from "./parts";
import { clockText } from "./trailMapRules";
import { Fold } from "./fit";
import styles from "./hub.module.scss";

const DASH = "–";

/* "{N} of {SEATS}": the people inside ("–" while unknown) of the seats ("–" for none). */
function ofText(inside: number, seats: number): JSX.Element {
  return <LocText entry={HUB_FMT.seatsOf} args={{ N: numArg(inside, Unit.Integer), SEATS: numArg(seats, Unit.Integer) }} />;
}

/* One row's tooltip. The lines are hubRules.seatTipParts' branches, in the design's order. */
function rowTip(r: LodgeSeatRow, twelve: boolean, t: Translate): JSX.Element {
  const p = seatTipParts(r);
  const pct = seatPercent(r.inside, r.seats);
  return (
    <TipLines lines={[
      r.name !== "" && <LocText key="n" entry={HUB_FMT.guestsRowCarSpaces} args={{ NAME: r.name }} />,
      p.full && <LocText key="f" entry={HUB_FMT.seatsFull} args={{ PCT: numArg(pct, Unit.Percentage) }} />,
      p.split && <LocText key="s" entry={HUB_FMT.seatsSplit} args={{ SKIERS: numArg(r.skiers, Unit.Integer), OTHERS: numArg(seatOthers(r), Unit.Integer) }} />,
      p.lunches && <LocText key="l" entry={HUB_FMT.seatsLunches} args={{ N: numArg(r.lunches, Unit.Integer) }} />,
      p.fullest && <LocText key="u" entry={HUB_FMT.seatsFullest} args={{ N: numArg(r.fullest, Unit.Integer), TIME: clockText(r.fullestMin, twelve) ?? DASH }} />,
      p.sinceLoad && t(HUB_LOC.skiersNoteSinceLoad),
      p.perMonth && <LocText key="m" entry={HUB_FMT.seatsPerMonth} args={{ N: numArg(r.perMonth, Unit.Integer) }} />,
      p.overFull && t(HUB_LOC.seatsTipOverFull),
      p.lever && t(HUB_LOC.seatsTipLever),
      p.noArrivals && t(HUB_LOC.seatsTipNoArrivals),
      p.noArrivalsOff && t(HUB_LOC.seatsTipNoArrivalsOff),
      p.noLink && <LocText key="nl" entry={HUB_FMT.seatsNoLink} args={{ DIST: numArg(LUNCH_LINK_M, Unit.Length) }} />,
      p.lunchLever && <LocText key="ll" entry={HUB_FMT.seatsLunchLever} args={{ DIST: numArg(LUNCH_LINK_M, Unit.Length) }} />,
    ]} />
  );
}

/* The row's name: the player's name (a plain string argument, gate R19), else the building word, numbered while the area has two of it. */
export function rowName(r: LodgeSeatRow, t: Translate): JSX.Element | string {
  const building = LODGE_BUILDING[r.item as BuildItemId];
  if (r.name !== "") return r.name;
  if (!building) return DASH;
  return r.number > 0 ? <LocText entry={HUB_FMT.lodgeBuildingNumbered} args={{ NAME: t(building), N: numArg(r.number, Unit.Integer) }} /> : t(building);
}

function SeatRow({ r, twelve, valueSamples, t }: { r: LodgeSeatRow; twelve: boolean; valueSamples: readonly JSX.Element[]; t: Translate }): JSX.Element {
  const [fill, rest] = seatBarParts(r.inside, r.seats);
  const custom = r.name !== "";
  return (
    <Tip tip={rowTip(r, twelve, t)}>
      <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.infoLine, styles.foldRow, styles.lodgeRow) }} onSelect={() => hubTriggers.focusBuilding(r.lodge)}>
        <div className={cx(custom ? styles.lodgeNameLabel : styles.infoLabel, styles.seatName)}>{rowName(r, t)}</div>
        <FlexBar
          className={cx(styles.guestTrack, styles.seatTrack)}
          parts={[{ grow: fill, className: styles.guestFill }, { grow: rest, className: styles.barRest }]}
        />
        <StableWidth samples={valueSamples} align="end">{ofText(r.inside, r.seats)}</StableWidth>
      </Button>
    </Tip>
  );
}

/** The fold over the shown area's seat rows (GuestsView filters them and draws the page part and the divider). Rows must not be empty. */
export function LodgeSeats({ rows, l, t }: { rows: readonly LodgeSeatRow[]; l: ResortLive | null; t: Translate }): JSX.Element {
  const loc = useLocalization();
  const twelve = !!loc && !!loc.unitSettings && loc.unitSettings.timeFormat === 1;   // TimeFormat.TwelveHours (LiftTable's rule)
  const total = seatTotals(rows);
  // The widest value the rows can show: three digits each way (a lodge over full, 604 of 300). Wider content grows its own cell.
  const valueSamples = [<LocText key="w" entry={HUB_FMT.seatsOf} args={{ N: "000", SEATS: "000" }} />];
  return (
    <Fold view="guests" id="seats" header label={t(HUB_LOC.guestsGroupSeats)}
      tip={<TipLines lines={[t(HUB_LOC.guestsTipSeatsAll), todaySummer(l) && t(HUB_LOC.seatsTipSummer), seatsLunchOff(rows) && t(HUB_LOC.seatsTipLunchOff)]} />}
      value={total.inside < 0 ? DASH : ofText(total.inside, total.seats)}>
      {rows.map((r) => <SeatRow key={`${r.lodge.index}:${r.lodge.version}`} r={r} twelve={twelve} valueSamples={valueSamples} t={t} />)}
    </Fold>
  );
}
