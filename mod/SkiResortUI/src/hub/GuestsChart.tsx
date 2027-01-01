/*
 * src/hub/GuestsChart.tsx - the guests of the last months as bars, under the line that the next star needs. The month that is still counting is an
 * outline. Only host divs with heights in percent, so the picture follows the text size.
 */
import { Unit } from "cs2/l10n";
import { STAR_NEED } from "../bindings";
import type { ResortStarsArea } from "../bindings";
import { useT } from "../l10n";
import { StarNumber } from "./cardParts";
import { guestMonths, monthChart } from "./cardRules";
import { HUB_FMT, HUB_LOC, monthName, monthShortName } from "./hubText";
import { LocText, Tip, TipLines, cx, numArg } from "./parts";
import { StarLine } from "./StarLine";
import styles from "./hub.module.scss";

const DASHES = 24;
const pct = (share: number): string => `${100 * share}%`;

export function GuestsChart({ area, month, thisMonth, lastMonth, lastNote }: {
  area: ResortStarsArea | null; month: number; thisMonth: number; lastMonth: number;
  /** What is special about the last month's count. */
  lastNote: string | false;
}): JSX.Element | null {
  const t = useT();
  const need = area?.needs.find((n) => n.kind === STAR_NEED.MonthGuests);
  const months = guestMonths(area ? area.months : [], month, thisMonth, lastMonth);
  const chart = monthChart(months, need ? need.goal : -1);
  if (months.length === 0) return null;
  const isLast = (m: number): boolean => m === (month + 11) % 12;
  return (
    <div className={styles.months}>
      <div className={styles.monthsPlot}>
        {chart.bars.map((b) => {
          const MONTH = monthName(b.month, t), N = numArg(b.guests, Unit.Integer);
          return (
            <Tip key={b.month} tip={<TipLines lines={[b.now ? <LocText key="n" entry={HUB_FMT.guestsSoFar} args={{ N, MONTH }} /> : <LocText key="n" entry={HUB_FMT.guestsInMonth} args={{ N, MONTH }} />, isLast(b.month) && lastNote]} />}>
              <div className={styles.monthCol}>
                <div className={styles.monthArea}>
                  <div className={cx(styles.monthBar, b.now && styles.monthBarNow)} style={{ height: pct(b.share) }}>
                    {b.inside && <div className={cx(styles.monthInside, b.now && styles.monthInsideNow)}>{N}</div>}
                  </div>
                  {!b.inside && <div className={styles.monthCount} style={{ bottom: pct(b.share) }}>{N}</div>}
                </div>
                <div className={styles.monthName}>{monthShortName(b.month, t)}</div>
              </div>
            </Tip>
          );
        })}
        {chart.goal >= 0 && (
          <div className={styles.monthLineBox}>
            <div className={styles.monthLine} style={{ bottom: pct(chart.goal) }}>
              {Array.from({ length: DASHES }, (_, i) => <div key={i} className={styles.monthDash} />)}
            </div>
          </div>
        )}
      </div>
      {need && area && (
        <Tip tip={<TipLines lines={[<StarLine key="s" kind={need.kind} now={need.now} goal={need.goal} star={area.stars + 1} />, t(HUB_LOC.starTipMonth)]} />}>
          <div className={styles.monthGoalBox}>
            <div className={styles.monthGoal} style={{ bottom: pct(chart.goal) }}>
              <StarNumber n={area.stars + 1} />
              <div className={styles.monthGoalCount}>{numArg(need.goal, Unit.Integer)}</div>
            </div>
          </div>
        </Tip>
      )}
    </div>
  );
}
