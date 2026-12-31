/*
 * src/hub/StarLine.tsx - what one thing does for the next resort star, in one line: "Lifts: 2 of 3 for star 3". For the build tiles, the dock, the
 * view tiles and the building card. No binding is read here: the building card is always mounted.
 */
import { Unit } from "cs2/l10n";
import { STAR_NEED } from "../bindings";
import type { ResortStarsArea } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry } from "../l10n";
import { HUB_FMT, HUB_LOC } from "./hubText";
import { LocText, numArg } from "./parts";
import { starUse } from "./starRules";

/** The name of each need, in the list of the next star too (ResortStars.tsx). */
export const NEED_NAME: Readonly<Record<number, LocEntry>> = {
  [STAR_NEED.Lift]: HUB_LOC.starLift,
  [STAR_NEED.Lodge]: HUB_LOC.starLodge,
  [STAR_NEED.Trail]: HUB_LOC.starTrail,
  [STAR_NEED.FirstGuest]: HUB_LOC.starGuest,
  [STAR_NEED.Attraction]: HUB_LOC.starAttraction,
  [STAR_NEED.MonthGuests]: HUB_LOC.starMonth,
  [STAR_NEED.YearProfit]: HUB_LOC.starProfit,
  [STAR_NEED.MountainLodge]: HUB_LOC.starMountain,
  [STAR_NEED.School]: HUB_LOC.starSchool,
  [STAR_NEED.Patrol]: HUB_LOC.starPatrol,
  [STAR_NEED.Extra]: HUB_LOC.starExtra,
  [STAR_NEED.Hotel]: HUB_LOC.starHotel,
  [STAR_NEED.GoodMonths]: HUB_LOC.starGood,
  [STAR_NEED.Green]: HUB_LOC.starGreen,
  [STAR_NEED.Blue]: HUB_LOC.starBlue,
  [STAR_NEED.Black]: HUB_LOC.starBlack,
};

const COUNTED: readonly number[] = [STAR_NEED.Lift, STAR_NEED.Lodge, STAR_NEED.Trail];

export function StarLine({ kind, now, goal, star }: { kind: number; now: number; goal: number; star: number }): JSX.Element {
  const t = useT(), THING = t(NEED_NAME[kind]), STAR = String(star);
  if (goal === 1 && COUNTED.indexOf(kind) < 0) return <LocText entry={HUB_FMT.starForOne} args={{ THING, STAR }} />;
  return <LocText entry={HUB_FMT.starFor} args={{ THING, N: numArg(now, Unit.Integer), GOAL: numArg(goal, Unit.Integer), STAR }} />;
}

/** The line about one more `part` (STAR_PART) for a tooltip. null while the next star asks for none. */
export function starTip(area: ResortStarsArea | null, part: number): JSX.Element | null {
  const use = starUse(area, part);
  return use && <StarLine key="star" kind={use.need.kind} now={use.need.now} goal={use.need.goal} star={use.star} />;
}
