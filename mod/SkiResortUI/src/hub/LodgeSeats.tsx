/*
 * src/hub/LodgeSeats.tsx - the words about a lodge's seats: "{N} of {SEATS}" (LodgeCard.tsx, the Guests view), the row's name and the tooltip of the
 * area's total. Every number is vanilla's own (the lodge's info panel), read by C# inside the lunch share job. Unknown people inside: "–".
 * Panel file (gate R11): the views subscribe lodgeSeats$ and hand rows in.
 */
import { Unit } from "cs2/l10n";
import type { BuildItemId, LodgeSeatRow, ResortLive } from "../bindings";
import type { Translate } from "../l10n";
import { seatsLunchOff, todaySummer } from "./hubRules";
import { HUB_FMT, HUB_LOC, LODGE_BUILDING } from "./hubText";
import { LocText, TipLines, numArg } from "./parts";

const DASH = "–";

/* "{N} of {SEATS}": the people inside ("–" while unknown) of the seats ("–" for none). */
export function ofText(inside: number, seats: number): JSX.Element {
  return <LocText entry={HUB_FMT.seatsOf} args={{ N: numArg(inside, Unit.Integer), SEATS: numArg(seats, Unit.Integer) }} />;
}

/* The row's name: the player's name (a plain string argument, gate R19), else the building word, numbered while the area has two of it. */
export function rowName(r: { item: string; number: number; name: string }, t: Translate): JSX.Element | string {
  const building = LODGE_BUILDING[r.item as BuildItemId];
  if (r.name !== "") return r.name;
  if (!building) return DASH;
  return r.number > 0 ? <LocText entry={HUB_FMT.lodgeBuildingNumbered} args={{ NAME: t(building), N: numArg(r.number, Unit.Integer) }} /> : t(building);
}

/** The Guests view's seat total tooltip (the old fold header's): what the seats count, summer, the lunch break off in Options. */
export function seatTotalTip(rows: readonly LodgeSeatRow[], l: ResortLive | null, t: Translate): JSX.Element {
  return <TipLines lines={[t(HUB_LOC.guestsTipSeatsAll), todaySummer(l) && t(HUB_LOC.seatsTipSummer), seatsLunchOff(rows) && t(HUB_LOC.seatsTipLunchOff)]} />;
}
