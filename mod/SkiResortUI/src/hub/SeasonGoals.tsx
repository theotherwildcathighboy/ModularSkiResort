/*
 * src/hub/SeasonGoals.tsx - the three goals of a ski area's season: one line on the Overview with a bar for each behind it, and their result on the
 * season card. Panel file (gate R11): subscribes seasonGoals$, seasonReport$.
 */
import type { ReactNode } from "react";
import { useValue } from "cs2/api";
import { Unit } from "cs2/l10n";
import type { Entity } from "cs2/utils";
import { SEASON_GOAL, seasonGoals$, seasonReport$ } from "../bindings";
import type { SeasonGoalRow, SeasonGoalsArea, SeasonWatchMonth } from "../bindings";
import type { LocEntry, Translate } from "../l10n";
import { Fold } from "./fit";
import { GOAL_PCT, buildsNow, cardGoals, goalShare, goalsOf, goalsWithNet, knownGoals, reachedCount, snowShortMonth } from "./goalRules";
import { monthOfKey, seasonFirstKey, yearOfKey } from "./historyRules";
import { HUB_FMT, HUB_LOC, monthName } from "./hubText";
import { LengthTip } from "./ResortStars";
import { seasonReportOf } from "./SeasonLink";
import { FlexBar, Glyph, LocText, SignedNum, Tip, TipLines, cx, numArg } from "./parts";
import styles from "./hub.module.scss";

const GOAL_TEXT: Readonly<Record<number, LocEntry>> = {
  [SEASON_GOAL.Guns]: HUB_LOC.goalGuns,
  [SEASON_GOAL.Green]: HUB_LOC.goalGreen,
  [SEASON_GOAL.Blue]: HUB_LOC.goalBlue,
  [SEASON_GOAL.Black]: HUB_LOC.goalBlack,
  [SEASON_GOAL.School]: HUB_LOC.goalSchool,
  [SEASON_GOAL.Park]: HUB_LOC.goalPark,
  [SEASON_GOAL.Lit]: HUB_LOC.goalLit,
  [SEASON_GOAL.Lifts]: HUB_LOC.goalLifts,
  [SEASON_GOAL.Guests]: HUB_LOC.goalGuests,
  [SEASON_GOAL.MonthGuests]: HUB_LOC.starMonth,
  [SEASON_GOAL.Rides]: HUB_LOC.goalRides,
  [SEASON_GOAL.Profit]: HUB_LOC.goalProfit,
  [SEASON_GOAL.NoLoss]: HUB_LOC.goalNoLoss,
  [SEASON_GOAL.LiftHours]: HUB_LOC.seasonLiftHours,
  [SEASON_GOAL.Net]: HUB_LOC.goalNet,
  [SEASON_GOAL.Trails]: HUB_LOC.starTrail,
  [SEASON_GOAL.Lodges]: HUB_LOC.starLodge,
  [SEASON_GOAL.MountainLodge]: HUB_LOC.starMountain,
  [SEASON_GOAL.Patrol]: HUB_LOC.starPatrol,
  [SEASON_GOAL.BusGuests]: HUB_LOC.goalBus,
  [SEASON_GOAL.Groomed]: HUB_LOC.goalGroomed,
  [SEASON_GOAL.Avalanches]: HUB_LOC.goalAvalanches,
};

/** What a goal counts, where its name does not say it. */
const GOAL_TIP: Readonly<Record<number, LocEntry>> = {
  [SEASON_GOAL.NoLoss]: HUB_LOC.goalTipFullMonth,
  [SEASON_GOAL.Groomed]: HUB_LOC.goalTipGroomed,
  [SEASON_GOAL.Avalanches]: HUB_LOC.goalTipAvalanches,
};

function goalValue(g: SeasonGoalRow): ReactNode {
  if (g.kind === SEASON_GOAL.Profit) return <SignedNum value={g.now} unit={Unit.Money} />;
  if (g.kind === SEASON_GOAL.NoLoss) return <LocText entry={HUB_FMT.goalLosses} args={{ N: numArg(g.now, Unit.Integer) }} />;
  if (g.kind === SEASON_GOAL.Avalanches) return <LocText entry={HUB_FMT.goalMost} args={{ N: numArg(Math.max(0, g.now), Unit.Integer), GOAL: numArg(g.goal, Unit.Integer) }} />;
  const unit = g.kind === SEASON_GOAL.LiftHours || g.kind === SEASON_GOAL.Groomed ? Unit.Percentage : g.kind === SEASON_GOAL.Net ? Unit.Money : Unit.Integer;
  return <LocText entry={HUB_FMT.starNow} args={{ N: numArg(Math.max(0, g.now), unit), GOAL: numArg(g.goal, unit) }} />;
}

/** `from`: SeasonGoalsArea.from. Before that month a goal of the season only says from when it counts, the one to build counts already. */
function GoalLine({ g, from, season, t }: { g: SeasonGoalRow; from: number; season: number; t: Translate }): JSX.Element {
  const share = Math.round(100 * goalShare(g)), later = from >= 0 && !buildsNow(g);
  const long = g.kind === SEASON_GOAL.Trails || g.kind === SEASON_GOAL.Lifts;
  const next = seasonFirstKey(season + 1);   // C# settles the goals when the next season year's first month begins
  const end = g.atEnd && <LocText key="e" entry={HUB_FMT.goalTipEnd} args={{ MONTH: monthName(monthOfKey(next), t), YEAR: String(yearOfKey(next)) }} />;
  const what = GOAL_TIP[g.kind];
  const open = what ? <TipLines lines={[t(what), end]} /> : long ? <LengthTip lift={g.kind === SEASON_GOAL.Lifts} /> : end;
  return (
    <Tip tip={g.reached ? t(HUB_LOC.goalReached) : open}>
      <div className={styles.starNeed}>
        <div className={styles.starNeedLine}>
          <div className={styles.starNeedName}>{t(GOAL_TEXT[g.kind])}</div>
          <div className={styles.starNeedValue}>
            {later ? <LocText entry={HUB_FMT.goalFrom} args={{ MONTH: monthName(from, t) }} /> : g.reached ? t(HUB_LOC.goalReached) : goalValue(g)}
          </div>
        </div>
        <FlexBar className={styles.passBar} parts={[{ grow: share, className: styles.starFill }, { grow: 100 - share, className: styles.barRest }]} />
      </div>
    </Tip>
  );
}

/** The goals of the ski area, its money goals with the season's result so far (goalsWithNet), as the season page shows it. */
function useGoals(sign: Entity): SeasonGoalsArea | null {
  const area = goalsOf(useValue(seasonGoals$), sign), report = seasonReportOf(useValue(seasonReport$), sign);
  const net = area && report && report.season === area.season && report.months > 0 ? Math.round(report.net) : null;
  return area && { ...area, goals: goalsWithNet(area.goals, net) };
}

/** The line on the Overview. Nothing while the area has no goals yet. */
export function SeasonGoals({ sign, t }: { sign: Entity; t: Translate }): JSX.Element {
  const area = useGoals(sign), goals = area ? knownGoals(area.goals) : [];
  if (!area || goals.length === 0) return <></>;
  const now = GOAL_PCT * reachedCount(area.last);
  return (
    <Fold view="overview" id="goals" label={t(area.from >= 0 ? HUB_LOC.goalTitleNext : HUB_LOC.goalTitle)}
      value={<LocText entry={HUB_FMT.starNow} args={{ N: numArg(reachedCount(goals), Unit.Integer), GOAL: numArg(goals.length, Unit.Integer) }} />}
      tip={<TipLines lines={[
        <LocText key="p" entry={HUB_FMT.goalTip} args={{ PCT: numArg(GOAL_PCT, Unit.Percentage) }} />, t(HUB_LOC.goalTipAll), t(HUB_LOC.goalTipMissed), area.from >= 0 && <LocText key="b" entry={HUB_FMT.goalTipNext} args={{ MONTH: monthName(area.from, t) }} />,
        now > 0 && <LocText key="n" entry={HUB_FMT.goalNow} args={{ PCT: numArg(now, Unit.Percentage) }} />, area.crowdDue && t(HUB_LOC.goalCrowd)]} />}>
      {goals.map((g) => <GoalLine key={g.kind} g={g} from={area.from} season={area.season} t={t} />)}
    </Fold>
  );
}

/** The result on the season card: a mark for each goal, their names and what they bring. */
export function CardGoals({ sign, season, watch, t }: { sign: Entity; season: number; watch: readonly SeasonWatchMonth[]; t: Translate }): JSX.Element {
  const r = cardGoals(useGoals(sign), season);
  if (!r) return <></>;
  const missedGuests = r.goals.some((g, i) => !r.done[i] && (g.kind === SEASON_GOAL.Guests || g.kind === SEASON_GOAL.MonthGuests || g.kind === SEASON_GOAL.Rides || g.kind === SEASON_GOAL.BusGuests));
  const short = missedGuests ? snowShortMonth(watch, season) : -1;
  return (
    <div className={cx(styles.cardPart, styles.cardGoals)}>
      {r.goals.map((g, i) => (
        <div key={g.kind} className={styles.cardGoal}>
          <Glyph src="Media/Glyphs/Checkmark.svg" className={cx(styles.cardGoalMark, r.done[i] && styles.cardGoalDone)} />
          <div className={cx(styles.cardGoalName, !r.done[i] && styles.cardGoalOpen)}>{t(GOAL_TEXT[g.kind])}</div>
        </div>
      ))}
      {r.pct > 0 && r.final && <div className={styles.cardGoalWord}><LocText entry={HUB_FMT.goalWord} args={{ PCT: numArg(r.pct, Unit.Percentage) }} /></div>}
      {r.pct > 0 && !r.final && <div className={styles.cardGoalWord}><LocText entry={HUB_FMT.goalWordSoFar} args={{ PCT: numArg(r.pct, Unit.Percentage) }} /></div>}
      {short >= 0 && <div className={styles.cardGoalWord}><LocText entry={HUB_FMT.goalSnow} args={{ MONTH: monthName(monthOfKey(short), t) }} /></div>}
    </div>
  );
}
