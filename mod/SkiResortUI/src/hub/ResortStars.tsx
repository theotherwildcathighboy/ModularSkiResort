/*
 * src/hub/ResortStars.tsx - the resort stars of a ski area: five marks, and what the next star still needs, each with a bar. And their
 * number in short, for the title bar and the list of areas.
 * Panel file (gate R11): subscribes resortStars$.
 */
import type { ReactNode } from "react";
import { useValue } from "cs2/api";
import { Unit } from "cs2/l10n";
import type { Entity } from "cs2/utils";
import { STAR_NEED, resortStars$ } from "../bindings";
import type { StarNeed } from "../bindings";
import type { LocEntry, Translate } from "../l10n";
import { HUB_FMT, HUB_LOC } from "./hubText";
import { FlexBar, Glyph, InfoLine, LocText, PagePart, SignedNum, Tip, TipLines, cx, numArg } from "./parts";
import { MAX_STARS, missingNeeds, needShare, starMarks, starsOf } from "./starRules";
import styles from "./hub.module.scss";

export const STAR_GLYPH = "Media/Glyphs/RatingStar.svg";

const NEED_TEXT: Readonly<Record<number, readonly [LocEntry, LocEntry | null]>> = {
  [STAR_NEED.Lift]: [HUB_LOC.starLift, null],
  [STAR_NEED.Lodge]: [HUB_LOC.starLodge, null],
  [STAR_NEED.Trail]: [HUB_LOC.starTrail, null],
  [STAR_NEED.FirstGuest]: [HUB_LOC.starGuest, null],
  [STAR_NEED.Attraction]: [HUB_LOC.starAttraction, HUB_LOC.starTipAttraction],
  [STAR_NEED.MonthGuests]: [HUB_LOC.starMonth, HUB_LOC.starTipMonth],
  [STAR_NEED.Grades]: [HUB_LOC.starGrades, HUB_LOC.starTipGrades],
  [STAR_NEED.YearProfit]: [HUB_LOC.starProfit, HUB_LOC.starTipProfit],
  [STAR_NEED.LiftHours]: [HUB_LOC.starHours, HUB_LOC.starTipHours],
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

function needValue(n: StarNeed): ReactNode {
  if (n.months < n.monthsNeeded) return <LocText entry={HUB_FMT.starMonths} args={{ N: numArg(n.months, Unit.Integer), GOAL: numArg(n.monthsNeeded, Unit.Integer) }} />;
  if (n.kind === STAR_NEED.YearProfit) return <SignedNum value={n.now} unit={Unit.Money} />;
  const unit = n.kind === STAR_NEED.LiftHours ? Unit.Percentage : Unit.Integer;
  return <LocText entry={HUB_FMT.starNow} args={{ N: numArg(n.now, unit), GOAL: numArg(n.goal, unit) }} />;
}

function NeedRow({ n, t }: { n: StarNeed; t: Translate }): JSX.Element {
  const [name, tip] = NEED_TEXT[n.kind], share = Math.round(100 * needShare(n));
  return (
    <Tip tip={tip && t(tip)}>
      <div className={styles.starNeed}>
        <div className={styles.starNeedLine}>
          <div className={styles.starNeedName}>{t(name)}</div>
          <div className={styles.starNeedValue}>{needValue(n)}</div>
        </div>
        <FlexBar className={styles.passBar} parts={[{ grow: share, className: styles.starFill }, { grow: 100 - share, className: styles.barRest }]} />
      </div>
    </Tip>
  );
}

/** Nothing while the area has no score yet. */
export function ResortStars({ sign, t }: { sign: Entity; t: Translate }): JSX.Element {
  const area = starsOf(useValue(resortStars$), sign);
  if (!area) return <></>;
  const missing = missingNeeds(area);
  return (
    <>
      <PagePart name={t(HUB_LOC.starTitle)} />
      <InfoLine header label={t(HUB_LOC.starTitle)} value={<StarMarks stars={area.stars} />}
        tip={<TipLines lines={[
          <LocText key="n" entry={HUB_FMT.starCount} args={{ N: numArg(area.stars, Unit.Integer), MAX: numArg(MAX_STARS, Unit.Integer) }} />,
          missing.length > 0 && t(HUB_LOC.starTipNext), t(HUB_LOC.starTip), t(HUB_LOC.starTipBonus)]} />} />
      {missing.map((n) => <NeedRow key={n.kind} n={n} t={t} />)}
    </>
  );
}
