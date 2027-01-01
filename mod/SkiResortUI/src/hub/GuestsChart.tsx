/*
 * src/hub/GuestsChart.tsx - the guests of the last months as bars, tourists and residents in the colors of the History page, under the line of the first star
 * that needs more of them. The month that is still counting is drawn as on that page: lighter, with a dashed edge.
 */
import { Unit } from "cs2/l10n";
import type { HistoryArea, ResortLive, ResortStarsArea } from "../bindings";
import { useT } from "../l10n";
import { StarNumber } from "./cardParts";
import { guestMonths, monthChart } from "./cardRules";
import type { MonthChart } from "./cardRules";
import { HISTORY_COLOR, Legend } from "./HistoryChart";
import { guestSplit } from "./historyRules";
import { HUB_FMT, HUB_LOC, monthName, monthShortName } from "./hubText";
import { LocText, Tip, TipLines, numArg } from "./parts";
import { StarLine } from "./StarLine";
import { guestGain } from "./starRules";
import styles from "./hub.module.scss";

const DASHES = 24;
const BAR_W = 44, BAR_H = 72;   // .monthSvg
const pct = (share: number): string => `${100 * share}%`;

/** One bar: the tourists, the residents on top of them. A month without the two parts is gray. */
function MonthBar({ b }: { b: MonthChart["bars"][number] }): JSX.Element {
  const high = Math.max(2, b.share * BAR_H), tourists = b.residents > 0 ? Math.round(high * b.touristShare) : high;
  const parts: [string, number, number][] = b.touristShare < 0 ? [[HISTORY_COLOR.lastSeasonBar, 0, high]]
    : [[HISTORY_COLOR.tourists, 0, tourists], [HISTORY_COLOR.residents, tourists, high]];
  return (
    <svg className={styles.monthSvg} viewBox={`0 0 ${BAR_W} ${BAR_H}`} preserveAspectRatio="none">
      {parts.map(([color, from, to]) => to > from && (
        <rect key={color} x={1} y={BAR_H - to + (from > 0 ? 0 : 0.5)} width={BAR_W - 2} height={Math.max(0.5, to - from - 1)} fill={color}
          fillOpacity={b.now ? 0.45 : 1} stroke={b.now ? color : "none"} strokeWidth={b.now ? 1 : 0} strokeDasharray={b.now ? "3 2" : undefined} />
      ))}
    </svg>
  );
}

export function GuestsChart({ area, history, l, month, lastNote }: {
  area: ResortStarsArea | null; history: HistoryArea | null; l: ResortLive | null; month: number;
  /** What is special about the last month's count. */
  lastNote: string | false;
}): JSX.Element | null {
  const t = useT();
  const need = guestGain(area);
  const months = guestMonths(area ? area.months : [], month, { guests: l ? l.guestsThisMonth : -1, tourists: l ? l.touristsThisMonth : -1, residents: l ? l.residentsThisMonth : -1 },
    { guests: l ? l.guestsLastMonth : -1, tourists: l ? l.touristsLastMonth : -1, residents: l ? l.residentsLastMonth : -1 }, (m) => guestSplit(history, m));
  const chart = monthChart(months, need ? need.goal : -1);
  if (months.length === 0) return null;
  const isLast = (m: number): boolean => m === (month + 11) % 12;
  return (
    <>
      <div className={styles.months}>
        <div className={styles.monthsPlot}>
          {chart.bars.map((b) => {
            const MONTH = monthName(b.month, t), N = numArg(b.guests, Unit.Integer);
            return (
              <Tip key={b.month} tip={<TipLines lines={[
                b.now ? <LocText key="n" entry={HUB_FMT.guestsSoFar} args={{ N, MONTH }} /> : <LocText key="n" entry={HUB_FMT.guestsInMonth} args={{ N, MONTH }} />,
                b.touristShare >= 0 && { label: t(HUB_LOC.historyTourists), value: numArg(b.tourists, Unit.Integer) },
                b.touristShare >= 0 && { label: t(HUB_LOC.historyResidents), value: numArg(b.residents, Unit.Integer) },
                isLast(b.month) && lastNote,
              ]} />}>
                <div className={styles.monthCol}>
                  <div className={styles.monthArea}>
                    <MonthBar b={b} />
                    {b.inside ? <div className={styles.monthInsideBox} style={{ height: pct(b.share) }}><div className={styles.monthInside}>{N}</div></div>
                      : <div className={styles.monthCount} style={{ bottom: pct(b.share) }}>{N}</div>}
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
        {need && (
          <Tip tip={<TipLines lines={[<StarLine key="s" kind={need.kind} now={need.now} goal={need.goal} star={need.star} />, t(HUB_LOC.starTipMonth)]} />}>
            <div className={styles.monthGoalBox}>
              <div className={styles.monthGoal} style={{ bottom: pct(chart.goal) }}>
                <StarNumber n={need.star} />
                <div className={styles.monthGoalCount}>{numArg(need.goal, Unit.Integer)}</div>
              </div>
            </div>
          </Tip>
        )}
      </div>
      <Legend items={[{ key: "t", color: HISTORY_COLOR.tourists, label: t(HUB_LOC.historyTourists) }, { key: "r", color: HISTORY_COLOR.residents, label: t(HUB_LOC.historyResidents) }]} />
    </>
  );
}
