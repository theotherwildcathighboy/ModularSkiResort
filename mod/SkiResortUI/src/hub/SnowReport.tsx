/*
 * src/hub/SnowReport.tsx - the ski area snow report: the board with its snow stake (SnowReportBoard), shown by the Welcome Sign card beside the
 * game's selected-info panel (always mounted at the "Game" hook, reads only snowCard$ and displayUnits$) and the hub's Today page.
 * Base and summit are the lowest and highest run node. Depth is the snow map there. New snow and season snowfall come from the climate
 * (C# SkiSnowReportSystem, nothing saved). Units: Options > Weather (cm / in, °C / °F), elevations Options > Lengths. A section inside
 * the game's panel would need moduleRegistry.extend and an internal game-ui path, which the gate bans. The card never takes a click.
 */
import { useValue } from "cs2/api";
import type { ReactNode } from "react";
import { Unit } from "cs2/l10n";
import { snowCard$ } from "../bindings";
import type { SnowReport } from "../bindings";
import { useT } from "../l10n";
import type { Translate } from "../l10n";
import styles from "./hub.module.scss";
import { SNOW_NOW_WORDS, snowStake } from "./hubRules";
import { HUB_FMT, HUB_LOC, monthName } from "./hubText";
import { LocText, Tip, cx, depthValue, numArg, useUnits } from "./parts";
import { SideCard } from "./SideCard";

/** A depth or a snowfall in whole cm as one text node, cm or in. Unknown (negative) gives "–". */
export function snowArg(cm: number, inches: boolean): JSX.Element | string {
  if (!(cm >= 0)) return "–";
  return inches
    ? <LocText entry={HUB_FMT.snowDepthIn} args={{ DEPTH: numArg(depthValue(cm, true), Unit.Integer) }} />
    : <LocText entry={HUB_FMT.snowDepth} args={{ DEPTH: numArg(cm, Unit.Integer) }} />;
}

/** One board row: a label, then the summit and base values in two fixed-width columns (Gameface has no grid: fixed boxes). */
function BoardRow({ label, summit, base, alt }: { label: string; summit: ReactNode; base: ReactNode; alt?: boolean }): JSX.Element {
  return (
    <div className={cx(styles.snowRow, alt && styles.snowRowAlt)}>
      <div className={styles.infoLabel}>{label}</div>
      <div className={styles.snowCol}>{summit}</div>
      <div className={styles.snowCol}>{base}</div>
    </div>
  );
}

const pct = (share: number): string => `${(share * 100).toFixed(2)}%`;

/** The snow stake: a ruler of the summit depth in the shown unit (hubRules.snowStake: 0-120 in or 0-300 cm, a taller scale over that), the
 *  snow up to the depth line and the last 24 hours' snow as a band on top. As tall as the board's head and five rows (same font size). */
export function SnowStake({ depthCm, newCm }: { depthCm: number; newCm: number }): JSX.Element | null {
  const t = useT();
  const s = snowStake(depthCm, newCm, useUnits().depthImperial);
  if (!s) return null;
  return (
    <div className={styles.stake}>
      <div className={styles.stakeUnit}>{t(s.inches ? HUB_LOC.snowStakeIn : HUB_LOC.snowStakeCm)}</div>
      <div className={styles.stakeBody}>
        {s.ticks.map((k, i) => k.label !== null && (
          <div key={`l${i}`} className={styles.stakeLabel} style={{ bottom: pct(k.at) }}>{numArg(k.label, Unit.Integer)}</div>
        ))}
        <div className={styles.stakePole}>
          <div className={styles.stakePack} style={{ height: pct(s.newFromAt) }} />
          {s.depthAt > s.newFromAt && <div className={styles.stakeNew} style={{ bottom: pct(s.newFromAt), height: pct(s.depthAt - s.newFromAt) }} />}
          {s.ticks.map((k, i) => <div key={i} className={cx(styles.stakeTick, k.major && styles.stakeTickMajor)} style={{ bottom: pct(k.at) }} />)}
          {s.depthAt > 0 && <div className={styles.stakeDepth} style={{ bottom: pct(s.depthAt) }} />}
        </div>
      </div>
    </div>
  );
}

/** The board and the stake beside it (the stake left of the rows: it stands for the mountain, the rows have Summit | Base columns).
 *  One element: the pager pages slot children, so the notes must not become a row of their own and strand on the next page. `tips`: the
 *  notes are the tooltips of the depth and the season rows (the hub's page holds the board alone at the largest text). The card beside the
 *  game's panel takes no mouse, so it writes them out. */
export function SnowReportBoard({ report: r, tips }: { report: SnowReport; tips?: boolean }): JSX.Element {
  if (!r.known) return <SnowReportRows report={r} />;
  return (
    <div>
      <div className={styles.snowBoard}>
        <SnowStake depthCm={r.summitDepthCm} newCm={r.summitNew24Cm} />
        <div className={styles.snowBoardRows}><SnowReportRows report={r} notes={false} tips={tips} /></div>
      </div>
      {!tips && <SnowReportNotes report={r} />}
    </div>
  );
}

/** The board's notes: the depth not measured yet, the season's first month. null = nothing to say. */
function snowNotes(r: SnowReport, t: Translate): { depth: string | null; season: JSX.Element | null } {
  const since = r.seasonFirstMonth >= 1 && r.seasonFirstMonth <= 12 ? monthName(r.seasonFirstMonth - 1, t) : null;
  return {
    depth: r.summitDepthCm < 0 || r.baseDepthCm < 0 ? t(HUB_LOC.snowReportNotMeasured) : null,
    season: since ? <LocText entry={HUB_FMT.snowReportSince} args={{ MONTH: since }} /> : null,
  };
}

function SnowReportNotes({ report: r }: { report: SnowReport }): JSX.Element {
  const note = snowNotes(r, useT());
  return (
    <>
      {note.depth && <div className={styles.snowCardNote}>{note.depth}</div>}
      {note.season && <div className={styles.snowCardNote}>{note.season}</div>}
    </>
  );
}

/** The report as a board : a Summit | Base head with the two elevations, then Temperature, Snowfall now, Snow depth,
 *  New snow in 24 hours and Season snowfall, each label once, and (notes) the season note. No box and no title, so a host can place it.
 *  Leaf component: it reads only displayUnits$ (always observed) and takes the report as a prop. */
export function SnowReportRows({ report: r, notes = true, tips }: { report: SnowReport; notes?: boolean; tips?: boolean }): JSX.Element {
  const t = useT();
  const inches = useUnits().depthImperial;
  if (!r.known) return <div className={styles.snowCardNote}>{t(HUB_LOC.snowReportNoRuns)}</div>;
  const temp = (c: number): ReactNode => (r.tempKnown ? numArg(c, Unit.Temperature, false, false) : "–");
  const tip = tips ? snowNotes(r, t) : null;
  const now = (v: number): string => { const word = SNOW_NOW_WORDS[v]; return word ? t(HUB_LOC[word]) : "–"; };
  return (
    <>
      <div className={styles.snowHead}>
        <div className={styles.snowHeadLabel} />
        <div className={styles.snowCol}><div className={styles.snowColName}>{t(HUB_LOC.snowReportSummit)}</div>{numArg(r.summitM, Unit.Height, false, false)}</div>
        <div className={styles.snowCol}><div className={styles.snowColName}>{t(HUB_LOC.snowReportBase)}</div>{numArg(r.baseM, Unit.Height, false, false)}</div>
      </div>
      <BoardRow alt label={t(HUB_LOC.snowReportTemp)} summit={temp(r.summitTempC)} base={temp(r.baseTempC)} />
      <BoardRow label={t(HUB_LOC.snowReportNow)} summit={now(r.summitSnowNow)} base={now(r.baseSnowNow)} />
      <Tip tip={tip?.depth ?? undefined}>
        <div><BoardRow alt label={t(HUB_LOC.snowReportDepth)} summit={snowArg(r.summitDepthCm, inches)} base={snowArg(r.baseDepthCm, inches)} /></div>
      </Tip>
      <Tip tip={t(HUB_LOC.snowReportNew24Tip)}>
        <div><BoardRow label={t(HUB_LOC.snowReportNew24)} summit={snowArg(r.summitNew24Cm, inches)} base={snowArg(r.baseNew24Cm, inches)} /></div>
      </Tip>
      <Tip tip={tip?.season ?? undefined}>
        <div><BoardRow alt label={t(HUB_LOC.snowReportSeason)} summit={snowArg(r.summitSeasonCm, inches)} base={snowArg(r.baseSeasonCm, inches)} /></div>
      </Tip>
      {notes && <SnowReportNotes report={r} />}
    </>
  );
}

/** The Welcome Sign card: a title, then the rows. Further blocks (the ski area's state, guests, net) go above the rows. */
export function SnowCard(): JSX.Element | null {
  const t = useT();
  const card = useValue(snowCard$);
  if (!card.shown) return null;
  return (
    <SideCard className={styles.snowCard} minRem={[370, 430]}>
      <div className={cx(styles.busCardTitle, styles.snowCardTitle)}>{t(HUB_LOC.snowReportTitle)}</div>
      <SnowReportBoard report={card.report} />
    </SideCard>
  );
}
