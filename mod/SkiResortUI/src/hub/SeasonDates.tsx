/*
 * src/hub/SeasonDates.tsx - the ski season of the shown area, one line above the trail list (RunsView): the opening month and the last
 * month, each between two arrows (trigger setAreaSeason; C# SkiSeasonSystem.Edit). They are the map's own months until the player moves one.
 * Every number is C#'s (ResortLive.seasonOpen / seasonClose, seasonMapOpen / seasonMapClose). Until C# answers a click the line shows the
 * clicked months, so two quick clicks move two months. An answer to an older click does not end that. The parent keys it by ski area.
 */
import { useEffect, useState } from "react";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import type { Entity } from "cs2/utils";
import { hubTriggers } from "../bindings";
import type { ResortLive } from "../bindings";
import type { Translate } from "../l10n";
import { seasonAnswered, seasonArg, seasonStep, seasonTips } from "./hubRules";
import type { SeasonMonths } from "./hubRules";
import { HUB_FMT, HUB_LOC, allMonthNames, monthName } from "./hubText";
import { Glyph, LocText, StableWidth, Tip, TipLines, cx, useResetAfter } from "./parts";
import type { TipLine } from "./parts";
import styles from "./hub.module.scss";

/** A click that C# never answers (the ski area is gone) stops showing after this long. */
const ANSWER_MS = 3000;

function MonthPicker({ lines, month, onStep, t }: { lines: ReadonlyArray<TipLine>; month: number; onStep: (by: -1 | 1) => void; t: Translate }): JSX.Element {
  const button = (by: -1 | 1): JSX.Element => (
    <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.rowToggle }} onSelect={() => onStep(by)}>
      <Glyph src={by < 0 ? "Media/Glyphs/ThickStrokeArrowLeft.svg" : "Media/Glyphs/ThickStrokeArrowRight.svg"} className={styles.rowToggleGlyph} />
    </Button>
  );
  return (
    <Tip tip={<TipLines lines={lines} />}>
      <div className={styles.seasonPicker}>
        {button(-1)}
        <StableWidth samples={allMonthNames(t)} align="center" className={styles.seasonMonth}>{monthName(month, t)}</StableWidth>
        {button(1)}
      </div>
    </Tip>
  );
}

export function SeasonDates({ sign, live, t }: { sign: Entity; live: ResortLive; t: Translate }): JSX.Element {
  const { seasonOpen, seasonClose } = live;
  const [sent, setSent] = useState<SeasonMonths | null>(null);
  useEffect(() => setSent((s) => (s && seasonAnswered(s, { open: seasonOpen, close: seasonClose }) ? null : s)), [seasonOpen, seasonClose]);
  useResetAfter(sent !== null, () => setSent(null), ANSWER_MS, [sent]);
  const now: SeasonMonths = sent ?? { open: seasonOpen, close: seasonClose };
  const map: SeasonMonths = { open: live.seasonMapOpen, close: live.seasonMapClose };
  const step = (part: "open" | "close") => (by: -1 | 1): void => {
    const next = seasonStep(now, part, by);
    setSent(next);
    hubTriggers.setAreaSeason(sign, seasonArg(next));
  };
  const tips = seasonTips(now, map);
  // the way back to the map's months: named while the area has others
  const mapLine = tips.map === "months" ? <LocText entry={HUB_FMT.seasonMap} args={{ FROM: monthName(map.open, t), TO: monthName(map.close, t) }} />
    : tips.map === "none" && t(HUB_LOC.seasonMapNone);
  const MONTH = monthName(now.close, t);
  const last = tips.last === "year" ? t(HUB_LOC.seasonYearTip) : tips.last === "own" ? <LocText key="l" entry={HUB_FMT.seasonLastTip} args={{ MONTH }} />
    : now.close >= 0 && <LocText key="l" entry={HUB_FMT.seasonLastMapTip} args={{ MONTH }} />;
  return (
    <div className={cx(styles.infoLine, styles.seasonRow)}>
      <div className={styles.infoLabel}>{t(HUB_LOC.seasonTitle)}</div>
      <MonthPicker lines={[t(HUB_LOC.seasonOpens), t(HUB_LOC.seasonOpensTip), mapLine]} month={now.open} onStep={step("open")} t={t} />
      <div className={styles.seasonDash}>–</div>
      <MonthPicker lines={[t(HUB_LOC.seasonLast), last, mapLine]} month={now.close} onStep={step("close")} t={t} />
    </div>
  );
}
