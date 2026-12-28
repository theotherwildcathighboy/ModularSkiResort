/*
 * src/hub/ResortStars.tsx - the resort stars of a ski area: five marks and the nearest things the next star still needs, the others in a fold.
 * And their number in short, for the title bar and the list of areas, and what the area is known for.
 * Panel file (gate R11): subscribes resortStars$.
 */
import type { ReactNode } from "react";
import { useValue } from "cs2/api";
import { Unit } from "cs2/l10n";
import type { Entity } from "cs2/utils";
import { SPECIALTY, STAR_NEED, resortStars$ } from "../bindings";
import type { ResortStarsArea, StarMonth, StarNeed } from "../bindings";
import type { LocEntry, Translate } from "../l10n";
import { Fold } from "./fit";
import { HUB_FMT, HUB_LOC, monthName } from "./hubText";
import { FlexBar, Glyph, InfoLine, LocText, PagePart, SignedNum, Tip, TipLines, cx, meterArg, numArg, useUnits } from "./parts";
import {
  BIG_VERTICAL_M, COUNT_FROM_M, EXPERT_VERTICAL_M, FULL_MAX_PCT, GOOD_GUESTS, HOTEL_WALK_M, LIFT_OPEN_PCT, MAX_STARS, NEEDS_SHOWN, SMALL_VERTICAL_M, SPECIALTY_PCT,
  doneNeeds, isOneThing, missingNeeds, monthWhy, needShare, starMarks, starsOf,
} from "./starRules";
import type { MonthWhy } from "./starRules";
import styles from "./hub.module.scss";

export const STAR_GLYPH = "Media/Glyphs/RatingStar.svg";

const NEED_TEXT: Readonly<Record<number, readonly [LocEntry, LocEntry | null]>> = {
  [STAR_NEED.Lift]: [HUB_LOC.starLift, null],
  [STAR_NEED.Lodge]: [HUB_LOC.starLodge, HUB_LOC.starTipLodge],
  [STAR_NEED.Trail]: [HUB_LOC.starTrail, null],
  [STAR_NEED.FirstGuest]: [HUB_LOC.starGuest, null],
  [STAR_NEED.Attraction]: [HUB_LOC.starAttraction, HUB_LOC.starTipAttraction],
  [STAR_NEED.MonthGuests]: [HUB_LOC.starMonth, HUB_LOC.starTipMonth],
  [STAR_NEED.YearProfit]: [HUB_LOC.starProfit, HUB_LOC.starTipProfit],
  [STAR_NEED.MountainLodge]: [HUB_LOC.starMountain, HUB_LOC.starTipMountain],
  [STAR_NEED.School]: [HUB_LOC.starSchool, null],
  [STAR_NEED.Patrol]: [HUB_LOC.starPatrol, null],
  [STAR_NEED.Extra]: [HUB_LOC.starExtra, HUB_LOC.starTipExtra],
  [STAR_NEED.Hotel]: [HUB_LOC.starHotel, null],
  [STAR_NEED.GoodMonths]: [HUB_LOC.starGood, null],
  [STAR_NEED.Green]: [HUB_LOC.starGreen, HUB_LOC.starTipColor],
  [STAR_NEED.Blue]: [HUB_LOC.starBlue, HUB_LOC.starTipColor],
  [STAR_NEED.Black]: [HUB_LOC.starBlack, HUB_LOC.starTipColor],
};

const WHY_TEXT: Readonly<Record<MonthWhy, LocEntry>> = {
  good: HUB_LOC.starWhyGood, guests: HUB_LOC.starWhyGuests, lifts: HUB_LOC.starWhyLifts, full: HUB_LOC.starWhyFull,
  fullTrails: HUB_LOC.starWhyFullTrails, fullLodges: HUB_LOC.starWhyFullLodges, fullLifts: HUB_LOC.starWhyFullLifts,
};

/** Five stars, the earned ones in gold. */
export function StarMarks({ stars, large }: { stars: number; large?: boolean }): JSX.Element {
  return (
    <div className={styles.starMarks}>
      {starMarks(stars).map((on, i) => <Glyph key={i} src={STAR_GLYPH} className={cx(styles.starMark, large && styles.starMarkLarge, on && styles.starMarkOn)} />)}
    </div>
  );
}

/** The number of stars in short, beside an area's name in the title bar and in the list of areas. Nothing without a star. */
export function StarCount({ sign }: { sign: Entity }): JSX.Element {
  const area = starsOf(useValue(resortStars$), sign);
  if (!area || !(area.stars > 0)) return <></>;
  return (
    <div className={styles.starCount}>
      <div>{String(Math.min(MAX_STARS, area.stars))}</div>
      <Glyph src={STAR_GLYPH} className={cx(styles.starCountMark, styles.starMarkOn)} />
    </div>
  );
}

/** Only a trail and a lift have a length to reach. A shorter one can stand there, so the row names it. */
const hasLength = (n: StarNeed): boolean => n.kind === STAR_NEED.Trail || n.kind === STAR_NEED.Lift;

function needValue(n: StarNeed, imperial: boolean, t: Translate): ReactNode {
  if (isOneThing(n) && hasLength(n)) return <LocText entry={HUB_FMT.starNoneLong} args={{ LENGTH: meterArg(COUNT_FROM_M, Unit.Length, imperial) }} />;
  if (isOneThing(n)) return t(HUB_LOC.starNone);
  if (n.months < n.monthsNeeded) return <LocText entry={HUB_FMT.starMonths} args={{ N: numArg(n.months, Unit.Integer), GOAL: numArg(n.monthsNeeded, Unit.Integer) }} />;
  if (n.kind === STAR_NEED.YearProfit) return <SignedNum value={n.now} unit={Unit.Money} />;
  return <LocText entry={HUB_FMT.starNow} args={{ N: numArg(n.now, Unit.Integer), GOAL: numArg(n.goal, Unit.Integer) }} />;
}

/** One month in the tip of the good months: the numbers that count for this star and what made it fall short. */
function MonthLine({ m, star, t }: { m: StarMonth; star: number; t: Translate }): JSX.Element {
  const MONTH = monthName(m.month, t), N = numArg(m.guests, Unit.Integer), WHY = t(WHY_TEXT[monthWhy(m, star)]);
  if (m.open < 0) return <LocText entry={HUB_FMT.starMonthOld} args={{ MONTH, N, WHY }} />;
  return star < MAX_STARS ? <LocText entry={HUB_FMT.starMonthFour} args={{ MONTH, N, OPEN: numArg(m.open, Unit.Percentage), WHY }} />
    : <LocText entry={HUB_FMT.starMonthLine} args={{ MONTH, N, OPEN: numArg(m.open, Unit.Percentage), FULL: numArg(m.full, Unit.Percentage), WHY }} />;
}

/** What counts as a trail or as a lift: for the stars and for the season goals. */
export function LengthTip({ lift }: { lift: boolean }): JSX.Element {
  const args = { LENGTH: meterArg(COUNT_FROM_M, Unit.Length, useUnits().lengthImperial) };
  return lift ? <LocText entry={HUB_FMT.starTipLift} args={args} /> : <LocText entry={HUB_FMT.starTipTrail} args={args} />;
}

/** The tips with a number in them. */
function NeedTip({ n, area, t }: { n: StarNeed; area: ResortStarsArea; t: Translate }): JSX.Element {
  const imperial = useUnits().lengthImperial, star = area.stars + 1;
  if (hasLength(n)) return <LengthTip lift={n.kind === STAR_NEED.Lift} />;
  if (n.kind === STAR_NEED.Hotel) return <LocText entry={HUB_FMT.starTipHotel} args={{ LENGTH: meterArg(HOTEL_WALK_M, Unit.Length, imperial) }} />;
  const args = { N: numArg(GOOD_GUESTS[star >= MAX_STARS ? 1 : 0], Unit.Integer), OPEN: numArg(LIFT_OPEN_PCT, Unit.Percentage), FULL: numArg(FULL_MAX_PCT, Unit.Percentage) };
  return (
    <TipLines lines={[
      star >= MAX_STARS ? <LocText key="r" entry={HUB_FMT.starTipGoodFull} args={args} /> : <LocText key="r" entry={HUB_FMT.starTipGood} args={args} />, t(HUB_LOC.starTipSeason),
      ...area.months.map((m, i) => <MonthLine key={i} m={m} star={star} t={t} />)]} />
  );
}

const TIP_WITH_NUMBERS: readonly number[] = [STAR_NEED.Trail, STAR_NEED.Lift, STAR_NEED.Hotel, STAR_NEED.GoodMonths];

function NeedRow({ n, area, t }: { n: StarNeed; area: ResortStarsArea; t: Translate }): JSX.Element {
  const [name, tip] = NEED_TEXT[n.kind], share = Math.round(100 * needShare(n)), months = n.kind === STAR_NEED.GoodMonths, imperial = useUnits().lengthImperial;
  return (
    <Tip tip={TIP_WITH_NUMBERS.indexOf(n.kind) >= 0 ? <NeedTip n={n} area={area} t={t} /> : tip && t(tip)}>
      <div className={styles.starNeed}>
        <div className={styles.starNeedLine}>
          <div className={styles.starNeedName}>{t(name)}</div>
          <div className={styles.starNeedValue}>{needValue(n, imperial, t)}</div>
        </div>
        {months && (
          <div className={styles.starMonths}>
            {Array.from({ length: n.goal }, (_, i) => <div key={i} className={cx(styles.starMonth, i < n.now && styles.starMonthOn)} />)}
          </div>
        )}
        {!months && !isOneThing(n) && (
          <FlexBar className={styles.passBar} parts={[{ grow: share, className: styles.starFill }, { grow: 100 - share, className: styles.barRest }]} />
        )}
      </div>
    </Tip>
  );
}

const KNOWN_TEXT: Readonly<Record<number, LocEntry>> = {
  [SPECIALTY.Families]: HUB_LOC.knownFamilies,
  [SPECIALTY.Experts]: HUB_LOC.knownExperts,
  [SPECIALTY.Night]: HUB_LOC.knownNight,
  [SPECIALTY.BigMountain]: HUB_LOC.knownBig,
  [SPECIALTY.Parks]: HUB_LOC.knownParks,
  [SPECIALTY.Lunches]: HUB_LOC.knownLunches,
  [SPECIALTY.SmallHill]: HUB_LOC.knownSmall,
  [SPECIALTY.Apres]: HUB_LOC.knownApres,
};

/** "Kids faster than you, Skiing past bedtime", "" without one. The tip names the guests and the need in plain words. */
export function knownText(area: ResortStarsArea | null, t: Translate): string {
  return area ? area.specialties.filter((s) => KNOWN_TEXT[s]).map((s) => t(KNOWN_TEXT[s])).join(", ") : "";
}

function KnownFor({ area, t }: { area: ResortStarsArea; t: Translate }): JSX.Element {
  const imperial = useUnits().lengthImperial;
  return (
    <InfoLine label={t(HUB_LOC.knownTitle)} value={knownText(area, t) || t(area.stars > 0 ? HUB_LOC.knownNone : HUB_LOC.knownNobody)}
      tip={<TipLines lines={[
        <LocText key="p" entry={HUB_FMT.knownTip} args={{ PCT: numArg(SPECIALTY_PCT, Unit.Percentage) }} />, t(HUB_LOC.knownTipFamilies),
        <LocText key="e" entry={HUB_FMT.knownTipExperts} args={{ HEIGHT: meterArg(EXPERT_VERTICAL_M, Unit.Height, imperial) }} />, t(HUB_LOC.knownTipNight),
        <LocText key="b" entry={HUB_FMT.knownTipBig} args={{ LENGTH: meterArg(COUNT_FROM_M, Unit.Length, imperial), HEIGHT: meterArg(BIG_VERTICAL_M, Unit.Height, imperial) }} />,
        t(HUB_LOC.knownTipParks), t(HUB_LOC.knownTipLunches), t(HUB_LOC.knownTipApres),
        <LocText key="s" entry={HUB_FMT.knownTipSmall} args={{ HEIGHT: meterArg(SMALL_VERTICAL_M, Unit.Height, imperial) }} />, t(HUB_LOC.knownTipMost)]} />} />
  );
}

/** Nothing while the area has no score yet. */
export function ResortStars({ sign, t }: { sign: Entity; t: Translate }): JSX.Element {
  const area = starsOf(useValue(resortStars$), sign);
  if (!area) return <></>;
  if (area.waits) {
    return (
      <>
        <PagePart name={t(HUB_LOC.starTitle)} />
        <InfoLine header label={t(HUB_LOC.starTitle)} value={<StarMarks stars={area.stars} />} />
        <div className={styles.starWaits}>{t(HUB_LOC.starWaits)}</div>
      </>
    );
  }
  const missing = missingNeeds(area), near = missing.slice(0, NEEDS_SHOWN), more = missing.slice(NEEDS_SHOWN), done = doneNeeds(area);
  return (
    <>
      <PagePart name={t(HUB_LOC.starTitle)} />
      <InfoLine header label={t(HUB_LOC.starTitle)} value={<StarMarks stars={area.stars} />}
        tip={<TipLines lines={[
          <LocText key="n" entry={HUB_FMT.starCount} args={{ N: numArg(area.stars, Unit.Integer), MAX: numArg(MAX_STARS, Unit.Integer) }} />,
          missing.length > 0 && t(HUB_LOC.starTipNext),
          missing.length > 0 && done.length > 0 && <LocText key="d" entry={HUB_FMT.starDone} args={{ LIST: done.map((n) => t(NEED_TEXT[n.kind][0])).join(" · ") }} />, t(HUB_LOC.starTip), t(HUB_LOC.starTipBonus)]} />} />
      {near.map((n) => <NeedRow key={n.kind} n={n} area={area} t={t} />)}
      {more.length > 0 && (
        <Fold view="overview" id="stars" label={t(HUB_LOC.starMore)} value={numArg(more.length, Unit.Integer)}>
          {more.map((n) => <NeedRow key={n.kind} n={n} area={area} t={t} />)}
        </Fold>
      )}
      <KnownFor area={area} t={t} />
    </>
  );
}
