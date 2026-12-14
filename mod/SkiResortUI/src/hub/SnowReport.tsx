/*
 * src/hub/SnowReport.tsx - the ski area snow report: the board with its snow stake (SnowReportBoard), shown by the Welcome Sign card beside the
 * game's selected-info panel (always mounted at the "Game" hook, reads only snowCard$ and displayUnits$) and the hub's Today page; the status
 * tooltip's lines.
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
import { snowStake } from "./hubRules";
import { HUB_FMT, HUB_LOC, monthName } from "./hubText";
import { LocText, cx, depthValue, numArg, useUnits } from "./parts";
import type { TipLine } from "./parts";

/** A depth or a snowfall in whole cm as one text node, cm or in. Unknown (negative) gives "–". */
function snowArg(cm: number, inches: boolean): JSX.Element | string {
  if (!(cm >= 0)) return "–";
  return inches
    ? <LocText entry={HUB_FMT.snowDepthIn} args={{ DEPTH: numArg(depthValue(cm, true), Unit.Integer) }} />
    : <LocText entry={HUB_FMT.snowDepth} args={{ DEPTH: numArg(cm, Unit.Integer) }} />;
}

/** "{SUMMIT} summit, {BASE} base" for one quantity. */
function pairText(summitCm: number, baseCm: number, inches: boolean): JSX.Element {
  return <LocText entry={HUB_FMT.snowReportPair} args={{ SUMMIT: snowArg(summitCm, inches), BASE: snowArg(baseCm, inches) }} />;
}

/** One elevation's head line value: the depth and the temperature, or the temperature alone while the depth is not measured. */
function atText(r: SnowReport, summit: boolean, inches: boolean): JSX.Element | string {
  const cm = summit ? r.summitDepthCm : r.baseDepthCm;
  const TEMP = r.tempKnown ? numArg(summit ? r.summitTempC : r.baseTempC, Unit.Temperature, false, false) : "–";
  return cm >= 0
    ? <LocText entry={HUB_FMT.snowReportAt} args={{ DEPTH: snowArg(cm, inches), TEMP }} />
    : <LocText entry={HUB_FMT.snowReportAtNoDepth} args={{ TEMP }} />;
}

function headLabel(r: SnowReport, summit: boolean): JSX.Element {
  const ELEV = numArg(summit ? r.summitM : r.baseM, Unit.Height, false, false);
  return summit
    ? <LocText entry={HUB_FMT.snowReportSummit} args={{ ELEV }} />
    : <LocText entry={HUB_FMT.snowReportBase} args={{ ELEV }} />;
}

/** The status tooltip's snow report lines (StatusBlock statusTip). None without a run outline. */
export function snowReportTipLines(r: SnowReport | undefined, t: Translate, inches: boolean): TipLine[] {
  if (!r || !r.known) return [];
  return [
    t(HUB_LOC.snowReportTitle),
    { label: headLabel(r, true), value: atText(r, true, inches) },
    { label: headLabel(r, false), value: atText(r, false, inches) },
    r.summitNew24Cm >= 0 && { label: t(HUB_LOC.snowReportNew24), value: pairText(r.summitNew24Cm, r.baseNew24Cm, inches) },
    r.summitSeasonCm >= 0 && { label: t(HUB_LOC.snowReportSeason), value: pairText(r.summitSeasonCm, r.baseSeasonCm, inches) },
  ];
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
 *  snow up to the depth line and the last 24 hours' snow as a band on top. As tall as the board's head and four rows (same font size). */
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

/** The board and the stake beside it (the stake left of the rows: it stands for the mountain, the rows have Summit | Base columns). */
export function SnowReportBoard({ report: r }: { report: SnowReport }): JSX.Element {
  if (!r.known) return <SnowReportRows report={r} />;
  return (
    <>
      <div className={styles.snowBoard}>
        <SnowStake depthCm={r.summitDepthCm} newCm={r.summitNew24Cm} />
        <div className={styles.snowBoardRows}><SnowReportRows report={r} notes={false} /></div>
      </div>
      <SnowReportNotes report={r} />
    </>
  );
}

/** The board's notes: the depth not measured yet, the season's first month. */
function SnowReportNotes({ report: r }: { report: SnowReport }): JSX.Element {
  const t = useT();
  const since = r.seasonFirstMonth >= 1 && r.seasonFirstMonth <= 12 ? monthName(r.seasonFirstMonth - 1, t) : null;
  const unmeasured = r.summitDepthCm < 0 || r.baseDepthCm < 0;
  return (
    <>
      {unmeasured && <div className={styles.snowCardNote}>{t(HUB_LOC.snowReportNotMeasured)}</div>}
      {since && <div className={styles.snowCardNote}><LocText entry={HUB_FMT.snowReportSince} args={{ MONTH: since }} /></div>}
    </>
  );
}

/** The report as a board : a Summit | Base head with the two elevations, then Temperature, Snow depth,
 *  New snow in 24 hours and Season snowfall, each label once, and (notes) the season note. No box and no title, so a host can place it.
 *  Leaf component: it reads only displayUnits$ (always observed) and takes the report as a prop. */
export function SnowReportRows({ report: r, notes = true }: { report: SnowReport; notes?: boolean }): JSX.Element {
  const t = useT();
  const inches = useUnits().depthImperial;
  if (!r.known) return <div className={styles.snowCardNote}>{t(HUB_LOC.snowReportNoRuns)}</div>;
  const temp = (c: number): ReactNode => (r.tempKnown ? numArg(c, Unit.Temperature, false, false) : "–");
  return (
    <>
      <div className={styles.snowHead}>
        <div className={styles.snowHeadLabel} />
        <div className={styles.snowCol}><div className={styles.snowColName}>{t(HUB_LOC.snowReportSummit)}</div>{numArg(r.summitM, Unit.Height, false, false)}</div>
        <div className={styles.snowCol}><div className={styles.snowColName}>{t(HUB_LOC.snowReportBase)}</div>{numArg(r.baseM, Unit.Height, false, false)}</div>
      </div>
      <BoardRow alt label={t(HUB_LOC.snowReportTemp)} summit={temp(r.summitTempC)} base={temp(r.baseTempC)} />
      <BoardRow label={t(HUB_LOC.snowReportDepth)} summit={snowArg(r.summitDepthCm, inches)} base={snowArg(r.baseDepthCm, inches)} />
      <BoardRow alt label={t(HUB_LOC.snowReportNew24)} summit={snowArg(r.summitNew24Cm, inches)} base={snowArg(r.baseNew24Cm, inches)} />
      <BoardRow label={t(HUB_LOC.snowReportSeason)} summit={snowArg(r.summitSeasonCm, inches)} base={snowArg(r.baseSeasonCm, inches)} />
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
    <div className={cx(styles.busCard, styles.snowCard)}>
      <div className={cx(styles.busCardTitle, styles.snowCardTitle)}>{t(HUB_LOC.snowReportTitle)}</div>
      <SnowReportBoard report={card.report} />
    </div>
  );
}
