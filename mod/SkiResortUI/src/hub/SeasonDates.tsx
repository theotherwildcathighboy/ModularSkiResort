/*
 * src/hub/SeasonDates.tsx - the ski season of the shown area, a fold above the trail list (RunsView): its months in force, also while the
 * climate sets them, and the area's own opening and last month (trigger setAreaSeason; C# SkiSeasonSystem.Edit).
 * Every number is C#'s (ResortLive.seasonOpen / seasonClose / seasonOwn). Until C# answers a click the rows show the clicked months, so
 * two quick clicks move two months. The parent keys it by ski area.
 */
import { useEffect, useState } from "react";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import type { Entity } from "cs2/utils";
import { hubTriggers } from "../bindings";
import type { ResortLive } from "../bindings";
import type { Translate } from "../l10n";
import { Fold } from "./fit";
import { seasonArg, seasonDates, seasonStep } from "./hubRules";
import type { SeasonMonths } from "./hubRules";
import { HUB_FMT, HUB_LOC, allMonthNames, monthName } from "./hubText";
import { Glyph, LocText, StableWidth, Tip, ToggleAct, cx } from "./parts";
import styles from "./hub.module.scss";

function MonthRow({ label, tip, month, onStep, t }: {
  label: string; tip?: string; month: number; onStep: (by: -1 | 1) => void; t: Translate;
}): JSX.Element {
  const button = (by: -1 | 1): JSX.Element => (
    <Tip tip={t(by < 0 ? HUB_LOC.opsUp : HUB_LOC.opsDown)}>
      <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.rowToggle }} onSelect={() => onStep(by)}>
        <Glyph src={by < 0 ? "Media/Glyphs/ThickStrokeArrowLeft.svg" : "Media/Glyphs/ThickStrokeArrowRight.svg"} className={styles.rowToggleGlyph} />
      </Button>
    </Tip>
  );
  return (
    <div className={cx(styles.infoLine, styles.infoSub)}>
      <Tip tip={tip}>
        <div className={styles.orderMain}><div className={styles.infoLabel}>{label}</div></div>
      </Tip>
      <div className={styles.orderMoves}>
        {button(-1)}
        <StableWidth samples={allMonthNames(t)} align="center" className={styles.seasonMonth}>{monthName(month, t)}</StableWidth>
        {button(1)}
      </div>
    </div>
  );
}

export function SeasonDates({ sign, live, t }: { sign: Entity; live: ResortLive; t: Translate }): JSX.Element {
  const { seasonOpen, seasonClose, seasonOwn } = live;
  const [sent, setSent] = useState<SeasonMonths | null>(null);
  useEffect(() => setSent(null), [seasonOpen, seasonClose, seasonOwn]);
  const now: SeasonMonths = sent ?? { own: seasonOwn, open: seasonOpen, close: seasonClose };
  const send = (next: SeasonMonths): void => {
    setSent(next);
    hubTriggers.setAreaSeason(sign, seasonArg(next));
  };
  const dates = seasonDates(now);
  return (
    <Fold view="runs" id="season" label={t(HUB_LOC.seasonFold)}
      value={dates === "none" ? t(HUB_LOC.seasonNone) : dates === "year" ? t(HUB_LOC.seasonAllYear)
        : <LocText entry={HUB_FMT.seasonMonths} args={{ FROM: monthName(now.open, t), TO: monthName(now.close, t) }} />}>
      <div className={cx(styles.infoLine, styles.infoSub, styles.seasonOwnRow)}>
        <ToggleAct label={t(HUB_LOC.seasonOwn)} tip={t(HUB_LOC.seasonOwnTip)} on={now.own} onSelect={() => send(seasonStep(now, "own", 0))} />
      </div>
      {now.own && <MonthRow label={t(HUB_LOC.seasonOpens)} tip={t(HUB_LOC.seasonOpensTip)} month={now.open} onStep={(by) => send(seasonStep(now, "open", by))} t={t} />}
      {now.own && <MonthRow label={t(HUB_LOC.seasonLast)} tip={t(HUB_LOC.seasonLastTip)} month={now.close} onStep={(by) => send(seasonStep(now, "close", by))} t={t} />}
    </Fold>
  );
}
