/*
 * src/hub/StarLine.tsx - what one thing does for the next resort star, in one line: "Lifts: 2 of 3 for star 3". For the build tiles, the dock, the
 * view tiles and the building card. No binding is read here: the building card is always mounted.
 */
import { Unit } from "cs2/l10n";
import { STAR_NEED, STAR_PART } from "../bindings";
import type { ResortStarsArea } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry } from "../l10n";
import { HUB_FMT, HUB_LOC } from "./hubText";
import { LocText, meterArg, numArg, useUnits } from "./parts";
import { COUNT_FROM_M, starUse } from "./starRules";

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
  [STAR_NEED.Lit]: HUB_LOC.goalLit,
};

const COUNTED: readonly number[] = [STAR_NEED.Lift, STAR_NEED.Lodge, STAR_NEED.Trail];

/** What counts as a lift or a trail, with the shortest length (ResortStarRules.CountFromM). */
export function LengthTip({ lift }: { lift: boolean }): JSX.Element {
  const args = { LENGTH: meterArg(COUNT_FROM_M, Unit.Length, useUnits().lengthImperial) };
  return lift ? <LocText entry={HUB_FMT.starTipLift} args={args} /> : <LocText entry={HUB_FMT.starTipTrail} args={args} />;
}

export function StarLine({ kind, now, goal, star }: { kind: number; now: number; goal: number; star: number }): JSX.Element {
  const t = useT(), THING = t(NEED_NAME[kind]), STAR = String(star);
  if (goal === 1 && COUNTED.indexOf(kind) < 0) return <LocText entry={HUB_FMT.starForOne} args={{ THING, STAR }} />;
  return <LocText entry={HUB_FMT.starFor} args={{ THING, N: numArg(now, Unit.Integer), GOAL: numArg(goal, Unit.Integer), STAR }} />;
}

/** The lines about one more of each part (STAR_PART) for a tooltip, none while the next star asks for none. The shortest length stands below only where one
 *  of the area's lifts or trails is left out by it. */
export function starTips(area: ResortStarsArea | null, ...parts: number[]): JSX.Element[] {
  const lines: JSX.Element[] = [];
  for (const part of parts) {
    const u = starUse(area, part);
    if (!u) continue;
    lines.push(<StarLine key={"star" + part} kind={u.use.need} now={u.use.now} goal={u.use.goal} star={u.star} />);
    if (u.use.tooShort > 0) lines.push(<LengthTip key={"long" + part} lift={part === STAR_PART.Lift} />);
  }
  return lines;
}
