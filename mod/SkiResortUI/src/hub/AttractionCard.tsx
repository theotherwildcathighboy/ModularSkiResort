/*
 * src/hub/AttractionCard.tsx - the open part of the attraction's page: a bar that grows toward the next star, with one piece for each part of the
 * ski area, and what would raise it. The whole calculation is in the fold below (AttractionView.tsx Receipt).
 * C# owns every number (HubRules.AttractionParts: whole points that add up to the attraction). Nothing here subscribes a binding.
 * Engine notes: EngineNotes/AttractionView.tsx.md
 */
import type { ReactNode } from "react";
import { Unit } from "cs2/l10n";
import { PROBLEM } from "../bindings";
import type { ProblemRow, ResortLive } from "../bindings";
import type { Translate } from "../l10n";
import { Lever, Problem } from "./cardParts";
import { PIC_COLOR, attractionBar } from "./cardRules";
import { PARK_GLYPH, PIC_GLYPH, hubIconOf } from "./hubIcons";
import { SCORE_MAX, SCORE_TICKS, gainShown, lodgeBaseLabelKey, varietyMissing } from "./hubRules";
import type { VarietyNeed } from "./hubRules";
import { HUB_FMT, HUB_LOC } from "./hubText";
import { IconText } from "./iconText";
import { Glyph, InfoLine, LocText, Tip, TipLines, cx, numArg } from "./parts";
import { ProblemText } from "./StatusBlock";
import styles from "./hub.module.scss";

const int = (v: number): ReturnType<typeof numArg> => numArg(v, Unit.Integer);
const at = (share: number): string => `${share * 100}%`;

/** The heading and the bar: 55 of the 100 that the next star asks for. */
export function AttractionPicture({ l, t }: { l: ResortLive | null; t: Translate }): JSX.Element {
  const held = !!l && l.attractionHeld, total = l && !held ? l.attraction : -1;
  const bar = attractionBar(l && !held ? [l.partLodge, l.partTrails, l.partLifts, l.partSchool, l.partParks] : [], total, SCORE_TICKS, SCORE_MAX);
  const glyphs = [PIC_GLYPH.lodge, PIC_GLYPH.trail, PIC_GLYPH.lift, hubIconOf("school")?.src ?? "", PARK_GLYPH[1]];
  const names = [HUB_LOC[lodgeBaseLabelKey(l)], HUB_LOC.receiptRowRuns, HUB_LOC.receiptRowLifts, HUB_LOC.receiptRowSchool, HUB_LOC.receiptRowParks];
  const value: ReactNode = held ? "…" : bar.goal > 0 ? <LocText entry={HUB_FMT.todayOfTotal} args={{ N: int(total), TOTAL: int(bar.goal) }} /> : int(total);
  return (
    <>
      <InfoLine header label={t(HUB_LOC.receiptResult)} value={bar.beside ? int(total) : value}
        tip={<TipLines lines={[t(HUB_LOC.receiptTipResult), held && t(HUB_LOC.tileTipHeld)]} />} />
      <Tip tip={<TipLines lines={[
        ...bar.parts.map((p) => ({ label: t(names[p.part]), value: int(p.points) })),
        <LocText key="bar" entry={HUB_FMT.scoreBarTip} args={{ NOW: held ? "…" : int(total), FULL: int(l ? l.attractionFull : -1) }} />,
      ]} />}>
        <div className={styles.at}>
          <div className={styles.atIcons}>
            {bar.parts.map((p) => p.icon && <div key={p.part} className={styles.atSpot} style={{ left: at(p.from), width: at(p.share) }}><Glyph src={glyphs[p.part]} className={styles.atIcon} /></div>)}
          </div>
          <div className={styles.atTrack}>
            {bar.parts.map((p, i) => <div key={p.part} className={cx(styles.atPart, i % 2 === 1 && styles.atPartLight)} style={{ left: at(p.from), width: at(p.share) }} />)}
            {bar.beside && <div className={styles.atValue} style={{ left: at(bar.share) }}>{value}</div>}
            {bar.stars.map((s) => <div key={s.star} className={cx(styles.atMark, s.share >= 1 && styles.atMarkEnd)} style={{ left: at(s.share) }} />)}
          </div>
          <div className={styles.atStars}>
            {bar.stars.map((s) => (
              <div key={s.star} className={cx(styles.atStar, s.share >= 1 && styles.atStarEnd)} style={s.share >= 1 ? undefined : { left: at(s.share) }}>
                <Glyph src={PIC_GLYPH.star} className={cx(styles.atIcon, styles.glyphGoldTone)} />
                <div>{String(s.star)}</div>
              </div>
            ))}
          </div>
        </div>
      </Tip>
    </>
  );
}

const NEEDS: readonly VarietyNeed[] = ["green", "blue", "black"];

/** The bonus for a trail of every level, while one is missing: the levels that are there, and a dashed ring around each missing one. */
function VarietyRow({ l, t }: { l: ResortLive | null; t: Translate }): JSX.Element | null {
  const miss = varietyMissing(l);
  if (miss.length === 0) return null;
  return (
    <>
      <Tip tip={<TipLines lines={[t(HUB_LOC.receiptRowVariety), <IconText key="v" entry={HUB_LOC.receiptTipVariety} />]} />}>
        <div className={styles.atLevels}>
          {NEEDS.map((n) => (
            <div key={n} className={styles.atLevel}>
              {miss.includes(n) && <svg className={styles.atRing} viewBox="0 0 32 32"><circle cx={16} cy={16} r={14} fill="none" stroke={PIC_COLOR.text} strokeWidth={2} strokeDasharray="5 4" /></svg>}
              <img src={hubIconOf(n)?.src} className={cx(styles.atLevelIcon, miss.includes(n) && styles.atLevelOff)} />
            </div>
          ))}
          <div className={styles.atBonus}>+15%</div>
        </div>
      </Tip>
      <Lever>{miss.length > 1 ? <IconText entry={HUB_LOC.receiptTipVariety} />
        : miss[0] === "green" ? <IconText entry={HUB_LOC.varietyLeverGreen} />
          : miss[0] === "blue" ? <IconText entry={HUB_LOC.varietyLeverBlue} /> : <IconText entry={HUB_LOC.varietyLeverBlack} />}</Lever>
    </>
  );
}

/** What holds the attraction down: a problem with what helps, else the bonus that is still open. */
export function AttractionHelp({ l, problem, t }: { l: ResortLive | null; problem: (code: number) => ProblemRow | null; t: Translate }): JSX.Element {
  const attraction = l ? l.attraction : -1;
  const noLodge = problem(PROBLEM.NoLodge), allOff = noLodge ? null : problem(PROBLEM.LodgesAllOff), school = problem(PROBLEM.SchoolNoGreenRun);
  return (
    <>
      {noLodge && <Problem><ProblemText p={noLodge} t={t} /></Problem>}
      {noLodge && gainShown(noLodge.ifFixed, attraction) && <Lever><LocText entry={HUB_FMT.problemGainLodge} args={{ A: int(noLodge.ifFixed) }} /></Lever>}
      {allOff && <Problem><ProblemText p={allOff} t={t} /></Problem>}
      {allOff && gainShown(allOff.ifFixed, attraction) && <Lever><LocText entry={HUB_FMT.problemGainLodgesOn} args={{ A: int(allOff.ifFixed) }} /></Lever>}
      {school && <Problem><ProblemText p={school} t={t} /></Problem>}
      <VarietyRow l={l} t={t} />
    </>
  );
}
