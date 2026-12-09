/*
 * src/hub/LodgeSeats.tsx - a lodge's seats (contract 80, 1.1 T345b, docs/research/1.1/T345-DESIGN.md). r30 buildings (contract 95): the per-lodge
 * rows left the Guests view's "Lodge seats" fold and became the "Seats" line in that lodge's fold of the Buildings view (BuildingsView.tsx); the
 * Guests view keeps only the area's total (seatTotalTip, the header tooltip it had). One line: "Seats", a fill bar of the people inside over the
 * seats, and "{N} of {SEATS}". Every number is vanilla's own (the lodge's info panel and the district panel), read by C# inside the lunch share
 * job. The tooltip: share full, skiers at lunch and other visitors, the fullest moment of the resort day, visitors per month, the over-full facts
 * and, on a roadless lodge, whether skiers lunch there (1.1 T351b, contract 82: a lift station within reach, no station, or the lunch break off
 * in Options). A line whose number is -1 is skipped. Over full is a full bar, the value says it. Unknown people inside: "–" and an empty track.
 * The line is no button: the building row above it flies to the lodge.
 * Panel file (gate R11): the views subscribe lodgeSeats$ and hand rows in. The pure rules (bar parts, share, which tooltip lines) are hubRules.seat*.
 */
import { Unit, useLocalization } from "cs2/l10n";
import type { BuildItemId, LodgeSeatRow, ResortLive } from "../bindings";
import type { Translate } from "../l10n";
import { LUNCH_LINK_M, seatBarParts, seatOthers, seatPercent, seatTipParts, seatsLunchOff, todaySummer } from "./hubRules";
import { HUB_FMT, HUB_LOC, LODGE_BUILDING } from "./hubText";
import { FlexBar, LocText, StableWidth, Tip, TipLines, cx, numArg } from "./parts";
import { clockText } from "./trailMapRules";
import styles from "./hub.module.scss";

const DASH = "–";

/* "{N} of {SEATS}": the people inside ("–" while unknown) of the seats ("–" for none). */
export function ofText(inside: number, seats: number): JSX.Element {
  return <LocText entry={HUB_FMT.seatsOf} args={{ N: numArg(inside, Unit.Integer), SEATS: numArg(seats, Unit.Integer) }} />;
}

/* One row's tooltip. The lines are hubRules.seatTipParts' branches, in the design's order. */
function rowTip(r: LodgeSeatRow, twelve: boolean, t: Translate): JSX.Element {
  const p = seatTipParts(r);
  const pct = seatPercent(r.inside, r.seats);
  return (
    <TipLines lines={[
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
export function rowName(r: { item: string; number: number; name: string }, t: Translate): JSX.Element | string {
  const building = LODGE_BUILDING[r.item as BuildItemId];
  if (r.name !== "") return r.name;
  if (!building) return DASH;
  return r.number > 0 ? <LocText entry={HUB_FMT.lodgeBuildingNumbered} args={{ NAME: t(building), N: numArg(r.number, Unit.Integer) }} /> : t(building);
}

/** The widest value a seat line can show: three digits each way (a lodge over full, 604 of 300). Wider content grows its own cell. */
const VALUE_SAMPLES = [<LocText key="w" entry={HUB_FMT.seatsOf} args={{ N: "000", SEATS: "000" }} />];

/** The "Seats" line of a lodge's fold (BuildingsView): label, fill bar, "{N} of {SEATS}", the seat tooltip. */
export function SeatLine({ r, t }: { r: LodgeSeatRow; t: Translate }): JSX.Element {
  const loc = useLocalization();
  const twelve = !!loc && !!loc.unitSettings && loc.unitSettings.timeFormat === 1;   // TimeFormat.TwelveHours (LiftTable's rule)
  const [fill, rest] = seatBarParts(r.inside, r.seats);
  return (
    <Tip tip={rowTip(r, twelve, t)}>
      <div className={cx(styles.infoLine, styles.infoSub)}>
        <div className={cx(styles.infoLabel, styles.seatName)}>{t(HUB_LOC.buildingsRowSeats)}</div>
        <FlexBar
          className={cx(styles.guestTrack, styles.seatTrack)}
          parts={[{ grow: fill, className: styles.guestFill }, { grow: rest, className: styles.barRest }]}
        />
        <StableWidth samples={VALUE_SAMPLES} align="end">{ofText(r.inside, r.seats)}</StableWidth>
      </div>
    </Tip>
  );
}

/** The Guests view's seat total tooltip (the old fold header's): what the seats count, summer, the lunch break off in Options. */
export function seatTotalTip(rows: readonly LodgeSeatRow[], l: ResortLive | null, t: Translate): JSX.Element {
  return <TipLines lines={[t(HUB_LOC.guestsTipSeatsAll), todaySummer(l) && t(HUB_LOC.seatsTipSummer), seatsLunchOff(rows) && t(HUB_LOC.seatsTipLunchOff)]} />;
}
