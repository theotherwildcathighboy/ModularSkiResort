/*
 * src/hub/SeasonView.tsx - one ski season of a ski area: its year as a chart, its totals against the season before, and what to improve
 * (C# SeasonReportRules). The arrows in the head step through the seasons on record.
 * The totals come from the history rows, the findings and the lift hours from seasonReport. The rows are flat, so the pager may split them.
 * Panel file (gate R11): subscribes history$, seasonReport$, resorts$, selectedResort$, lifts$.
 * Engine notes: EngineNotes/SeasonView.tsx.md
 */
import { useMemo, useState } from "react";
import type { ReactNode } from "react";
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import { SEASON_FINDING, history$, lifts$, resorts$, sameEntity, seasonReport$, selectedResort$ } from "../bindings";
import type { LiftRow, SeasonFinding } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import { BarChart, HISTORY_COLOR, Legend } from "./HistoryChart";
import type { ChartBehind, ChartSeries } from "./HistoryChart";
import { Segment, axisLabels, bucketTitle, pad2, slotsOf, stateLine } from "./HistoryView";
import {
  compareSeason, liftHours, linePoints, monthBuckets, monthOfKey, monthSpan, niceMax, pctChange, seasonFirstKey, seasonIsOneYear, seasonTotals, seasonsOf,
  setSeasonFirstMonth0, sumAreas, yearOfKey,
} from "./historyRules";
import type { HistoryBucket, SeasonTotals } from "./historyRules";
import { HUB_ICON } from "./hubIcons";
import { seasonPick$ } from "./hubState";
import { HUB_FMT, HUB_LOC, monthName } from "./hubText";
import { AssetIcon, Glyph, InfoLine, LocText, Num, PagePart, SignedNum, StableWidth, Tip, TipLines, cx, numArg, useNumberSamples } from "./parts";
import type { NumberSamples, TipLine } from "./parts";
import { currentResort, resortEntries } from "./resortData";
import { RevenueChart } from "./RevenueChart";
import { SeasonName, seasonReportOf } from "./SeasonLink";
import styles from "./hub.module.scss";

/** The chart's plot height in rem. */
const H_YEAR = 120;
const DASH = "–";
const round = (v: number): number => Math.round(v);
const pos = (v: number): number => (v > 0 ? v : 0);

const FINDING_ICON: Readonly<Record<number, string>> = {
  [SEASON_FINDING.EndEarlier]: "Media/Game/Icons/Calendar.svg",
  [SEASON_FINDING.OpenLater]: "Media/Game/Icons/Calendar.svg",
  [SEASON_FINDING.LiftNoTrail]: HUB_ICON.lift.src,
  [SEASON_FINDING.DepotNoLine]: "Media/Game/Icons/BusLine.svg",
};

/** The head: the season's name between two arrows. An arrow without a season on its side is dim and does nothing. */
function SeasonHead({ season, first, last, onPick }: { season: number; first: number; last: number; onPick: (s: number) => void }): JSX.Element {
  const arrow = (by: -1 | 1): JSX.Element => {
    const ok = season + by >= first && season + by <= last;
    return (
      <Button focusKey={FOCUS_DISABLED} disabled={!ok} theme={{ button: cx(styles.rowToggle, !ok && styles.rowToggleOff) }} onSelect={() => { if (ok) onPick(season + by); }}>
        <Glyph src={by < 0 ? "Media/Glyphs/ThickStrokeArrowLeft.svg" : "Media/Glyphs/ThickStrokeArrowRight.svg"} className={styles.rowToggleGlyph} />
      </Button>
    );
  };
  return (
    <div className={styles.seasonHead}>
      {arrow(-1)}
      <div className={styles.seasonHeadName}><SeasonName season={season} /></div>
      {arrow(1)}
    </div>
  );
}

/** The year: income up, costs down, the net as a line, the season before in gray behind. */
function YearChart({ now, before, samples, t }: { now: readonly HistoryBucket[]; before: readonly HistoryBucket[] | null; samples: NumberSamples; t: Translate }): JSX.Element {
  const [hover, setHover] = useState(-1);
  let up = 0, down = 0;
  for (const x of before ? [...now, ...before] : now) {
    if (x.none) continue;
    up = Math.max(up, x.income, x.net);
    down = Math.max(down, x.costs, -x.net);
  }
  const top = up > 0 ? niceMax(up) : 0, bottom = down > 0 ? niceMax(down) : 0;
  const topLabel = <Num value={top} unit={Unit.Money} />, bottomLabel = <SignedNum value={-bottom} unit={Unit.Money} />;
  const income: ChartSeries[] = [{ key: "i", color: HISTORY_COLOR.income, value: (i) => pos(now[i].income) }];
  const costs: ChartSeries[] = [{ key: "c", color: HISTORY_COLOR.costs, value: (i) => pos(now[i].costs) }];
  const net = (x: HistoryBucket): number => x.net;
  const behind: ChartBehind | null = before ? {
    up: before.map((x) => (x.none ? NaN : pos(x.income))), down: before.map((x) => (x.none ? NaN : pos(x.costs))),
    line: { key: "pn", color: HISTORY_COLOR.lastSeason, points: linePoints(before, net) },
  } : null;
  const h = hover >= 0 && hover < now.length ? now[hover] : null;
  const prev = before && h ? before[hover] : null;
  const money = (label: LocEntry, v: number): TipLine => ({ label: t(label), value: <StableWidth samples={samples.money} align="end"><SignedNum value={round(v)} unit={Unit.Money} /></StableWidth> });
  const tip = !h ? t(HUB_LOC.historyTipChart) : <TipLines lines={h.none ? [bucketTitle(h, t), stateLine(h, t)] : [
    bucketTitle(h, t), stateLine(h, t),
    { label: t(HUB_LOC.historyGuests), value: <Num value={round(h.guests)} unit={Unit.Integer} /> },
    money(HUB_LOC.historyIncome, h.income), money(HUB_LOC.historyCosts, -h.costs), money(HUB_LOC.historyNet, h.net),
    prev && !prev.none && <LocText key="ls" entry={HUB_FMT.historyTipBefore} args={{
      MONTH: monthName(monthOfKey(prev.key), t), YEAR: String(yearOfKey(prev.key)), N: numArg(round(prev.net), Unit.Money, true) }} />,
  ]} />;
  const slots = slotsOf(now);
  return (
    <>
      <BarChart slots={slots} up={income} down={costs} line={{ key: "n", color: HISTORY_COLOR.net, points: linePoints(now, net) }} behind={behind} scale={{ top, bottom }}
        height={H_YEAR} hover={hover} onHover={setHover} topLabel={topLabel} bottomLabel={bottomLabel} sizers={[topLabel, bottomLabel, "0"]} axis={axisLabels(now, t)} tip={tip} />
      <Legend items={[
        { key: "i", color: HISTORY_COLOR.income, label: t(HUB_LOC.historyIncome) },
        { key: "c", color: HISTORY_COLOR.costs, label: t(HUB_LOC.historyCosts) },
        { key: "n", color: HISTORY_COLOR.net, label: t(HUB_LOC.historyNet), line: true },
        ...(before ? [{ key: "ls", color: HISTORY_COLOR.lastSeason, label: t(HUB_LOC.historyLastSeason) }] : []),
        ...(slots.some((x) => x.gap) ? [{ key: "g", color: "", label: t(HUB_LOC.historyGap), hatch: true }] : []),
      ]} />
    </>
  );
}

/** One total: label, the value, the change against the season before (a StableWidth cell each, so nothing jitters). */
function TotalRow({ label, value, change, tip, wide }: {
  label: string; value: JSX.Element | string; change: JSX.Element | string; tip: ReactNode; wide: readonly string[];
}): JSX.Element {
  return (
    <Tip tip={tip}>
      <div className={styles.infoLine}>
        <div className={styles.infoLabel}>{label}</div>
        <StableWidth samples={wide} align="end" className={styles.valueCell}>{value}</StableWidth>
        <div className={styles.histSeasonChange}>{change}</div>
      </div>
    </Tip>
  );
}

/** The season's name after "vs": "2027/28", or "2027" where the season starts in January. */
const seasonShort = (season: number): string => (seasonIsOneYear() ? String(season) : `${season}/${pad2(season + 1)}`);

function Totals({ s, hours, samples, t }: { s: SeasonTotals; hours: ReturnType<typeof liftHours>; samples: NumberSamples; t: Translate }): JSX.Element {
  const { now, nowWhole: whole, before, best } = s;
  const cmp = !!whole && !!before;
  const pct = (a: number, b: number): JSX.Element | string => {
    const p = cmp ? pctChange(a, b) : null;
    return cmp ? <StableWidth samples={samples.percent} align="end">{p === null ? DASH : <SignedNum value={p} unit={Unit.Percentage} />}</StableWidth> : DASH;
  };
  const tipOf = (label: LocEntry, v: number | null, unit: Unit): ReactNode => <TipLines lines={[t(label),
    cmp && v !== null && <LocText key="b" entry={HUB_FMT.historySeasonBefore} args={{ N: numArg(round(v), unit, unit === Unit.Money) }} />]} />;
  const name = (key: number): string => monthName(monthOfKey(key), t);
  const netDiff = cmp && whole && before ? whole.net - before.net : null;
  const avgTicket = now.ticketsPaid > 0 ? now.ticketIncome / now.ticketsPaid : -1;
  return (
    <>
      <InfoLine
        header
        className={styles.pagerKeepTail}
        label={t(HUB_LOC.seasonTotals)}
        value={<div className={styles.histVs}><LocText entry={HUB_FMT.historySeasonVs} args={{ SEASON: seasonShort(s.season - 1) }} /></div>}
        tip={<TipLines lines={[
          now.current && t(HUB_LOC.historySeasonTip),
          cmp && whole ? <LocText key="c" entry={HUB_FMT.historySeasonCompared} args={{ FROM: name(whole.firstKey), TO: name(whole.lastKey) }} /> : t(HUB_LOC.historySeasonNoCompare),
        ]} />}
      />
      <TotalRow label={t(HUB_LOC.historyNet)} wide={samples.money} value={<SignedNum value={round(now.net)} unit={Unit.Money} />}
        change={netDiff === null ? DASH : <StableWidth samples={samples.money} align="end"><SignedNum value={round(netDiff)} unit={Unit.Money} /></StableWidth>}
        tip={tipOf(HUB_LOC.historyNet, before ? before.net : null, Unit.Money)} />
      <TotalRow label={t(HUB_LOC.historyGuests)} wide={samples.count} value={<Num value={round(now.guests)} unit={Unit.Integer} />}
        change={pct(whole ? whole.guests : 0, before ? before.guests : 0)} tip={tipOf(HUB_LOC.historyGuests, before ? before.guests : null, Unit.Integer)} />
      <TotalRow label={t(HUB_LOC.historySkiDays)} wide={samples.count} value={now.skiDays >= 0 ? <Num value={round(now.skiDays)} unit={Unit.Integer} /> : DASH}
        change={whole && before && whole.skiDays >= 0 && before.skiDays >= 0 ? pct(whole.skiDays, before.skiDays) : DASH}
        tip={tipOf(HUB_LOC.historySkiDays, before && before.skiDays >= 0 ? before.skiDays : null, Unit.Integer)} />
      <InfoLine
        label={t(HUB_LOC.historyBestMonth)}
        value={best && best.guests > 0 ? <LocText entry={HUB_FMT.historyBestValue} args={{ MONTH: name(best.key), N: numArg(round(best.guests), Unit.Integer) }} /> : DASH}
        tip={best && best.guests > 0 ? <LocText entry={HUB_FMT.historyBestTip} args={{ MONTH: name(best.key), YEAR: String(yearOfKey(best.key)),
          N: numArg(round(best.guests), Unit.Integer), NET: numArg(round(best.net), Unit.Money, true) }} /> : undefined}
      />
      <InfoLine
        label={t(HUB_LOC.seasonTrips)}
        value={s.firstTrips < 0 ? DASH : s.firstTrips === s.lastTrips ? name(s.firstTrips)
          : <LocText entry={HUB_FMT.seasonMonthsRun} args={{ A: name(s.firstTrips), B: name(s.lastTrips) }} />}
        tip={t(HUB_LOC.seasonTripsTip)}
      />
      {hours && <InfoLine
        label={t(HUB_LOC.seasonLiftHours)}
        value={<Num value={hours.openPct} unit={Unit.Percentage} />}
        tip={<TipLines lines={[t(HUB_LOC.seasonLiftHoursTip),
          { label: t(HUB_LOC.seasonHoursNoTrail), value: <Num value={hours.snowPct} unit={Unit.Percentage} /> },
          { label: t(HUB_LOC.seasonHoursStorm), value: <Num value={hours.stormPct} unit={Unit.Percentage} /> },
          { label: t(HUB_LOC.seasonHoursOff), value: <Num value={hours.offPct} unit={Unit.Percentage} /> }]} />}
      />}
      <InfoLine
        label={t(HUB_LOC.historyAvgTicket)}
        value={avgTicket >= 0 ? <Num value={round(avgTicket)} unit={Unit.Money} /> : DASH}
        tip={<LocText entry={HUB_FMT.historyAvgTicketTip} args={{ N: numArg(round(now.ticketsPaid), Unit.Integer) }} />}
      />
    </>
  );
}

/** "April", "April and May", "November to January", "5 months": an argument of a finding's text, so a string or a LocText. */
function monthsArg(mask: number, t: Translate): JSX.Element | string {
  const m = monthSpan(mask);
  if (m.kind === "one") return monthName(m.a, t);
  if (m.kind === "count") return <LocText entry={HUB_FMT.seasonMonthsCount} args={{ N: numArg(m.n, Unit.Integer) }} />;
  const ends = { A: monthName(m.a, t), B: monthName(m.b, t) };
  return m.kind === "two" ? <LocText entry={HUB_FMT.seasonMonthsTwo} args={ends} /> : <LocText entry={HUB_FMT.seasonMonthsRun} args={ends} />;
}

/** One finding: the fact, then the change. Only new dates name a saving: snow guns and a bus line cost money. */
function FindingRow({ f, lifts, t }: { f: SeasonFinding; lifts: readonly LiftRow[]; t: Translate }): JSX.Element {
  const cost = numArg(f.cost, Unit.Money), money = numArg(f.worth, Unit.Money);
  const months = monthsArg(f.monthMask, t);
  const lift = lifts.find((l) => sameEntity(l.entity, f.lift));
  let fact: JSX.Element, lever: JSX.Element | string;
  switch (f.kind) {
    case SEASON_FINDING.LiftNoTrail:
      fact = <LocText entry={HUB_FMT.seasonFindLift} args={{ LIFT: lift ? lift.name : t(HUB_LOC.todaySomeLift), MONTHS: months, COST: cost }} />;
      lever = t(HUB_LOC.seasonFindGuns);
      break;
    case SEASON_FINDING.DepotNoLine:
      fact = <LocText entry={HUB_FMT.seasonFindDepot} args={{ MONTHS: months, COST: cost }} />;
      lever = t(HUB_LOC.seasonFindBus);
      break;
    default:
      fact = f.guests > 0 ? <LocText entry={HUB_FMT.seasonFindFew} args={{ MONTHS: months, N: numArg(f.guests, Unit.Integer), COST: cost }} />
        : <LocText entry={HUB_FMT.seasonFindNone} args={{ MONTHS: months, COST: cost }} />;
      lever = f.kind === SEASON_FINDING.EndEarlier ? <LocText entry={HUB_FMT.seasonFindEnd} args={{ MONEY: money, MONTH: monthName(f.month, t) }} />
        : <LocText entry={HUB_FMT.seasonFindOpen} args={{ MONEY: money, MONTH: monthName(f.month, t) }} />;
  }
  return (
    <div className={styles.seasonFind}>
      <AssetIcon src={FINDING_ICON[f.kind] ?? FINDING_ICON[SEASON_FINDING.EndEarlier]} className={styles.seasonFindIcon} />
      <div className={styles.seasonFindText}>
        <div>{fact}</div>
        <div className={styles.seasonFindLever}>{lever}</div>
      </div>
    </div>
  );
}

export function SeasonView(): JSX.Element {
  const t = useT();
  const samples = useNumberSamples();
  const history = useValue(history$);
  if (history.length > 0) setSeasonFirstMonth0(history[0].seasonFirstMonth0);
  const reports = useValue(seasonReport$);
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const lifts = useValue(lifts$);
  const pick = useValue(seasonPick$);
  const [city, setCity] = useState(false);
  const cur = currentResort(resortEntries(resorts), selected);
  const sign = cur.row && !cur.isUnlinked ? cur.row.sign : null;
  const report = seasonReportOf(reports, sign);
  const area = useMemo(() => (city ? sumAreas(history) : sign ? history.find((h) => h && sameEntity(h.sign, sign)) ?? null : null), [history, city, sign]);
  const range = seasonsOf(area);
  const season = range ? Math.min(range.last, Math.max(range.first, pick >= 0 ? pick : report ? report.season : range.last)) : -1;
  const totals = useMemo(() => seasonTotals(area, season), [area, season]);
  const year = useMemo(() => (area ? monthBuckets(area, seasonFirstKey(season), seasonFirstKey(season) + 11) : []), [area, season]);
  const before = useMemo(() => compareSeason(area, season), [area, season]);
  const hours = !city && report ? liftHours(report.watch, season) : null;
  const findings = !city && report && report.over === season ? report.findings : [];

  const scope = history.length > 1 && (
    <div className={styles.histControls}>
      <Segment
        options={["area", "city"] as const}
        value={city ? "city" : "area"}
        label={(k) => t(k === "area" ? HUB_LOC.historyScopeArea : HUB_LOC.historyScopeCity)}
        tip={() => t(HUB_LOC.historyTipScope)}
        onSelect={(k) => setCity(k === "city")}
      />
    </div>
  );
  return (
    <>
      <PagePart name={t(HUB_LOC.pageSeasonYear)} />
      {range && <SeasonHead season={season} first={range.first} last={range.last} onPick={(s) => seasonPick$.update(s)} />}
      {scope}
      {!totals ? <div className={styles.histNote}>{t(!sign && !city ? HUB_LOC.historyUnlinked : HUB_LOC.historyEmpty)}</div> : (
        <>
          <YearChart now={year} before={before} samples={samples} t={t} />
          <Totals s={totals} hours={hours} samples={samples} t={t} />
          {findings.length > 0 && (
            <>
              <PagePart name={t(HUB_LOC.seasonFindings)} />
              <InfoLine header className={styles.pagerKeepTail} label={t(HUB_LOC.seasonFindings)} tip={t(HUB_LOC.seasonFindingsTip)} />
              {findings.map((f, i) => <FindingRow key={i} f={f} lifts={lifts} t={t} />)}
            </>
          )}
          <PagePart name={t(HUB_LOC.pageHistoryMoney)} />
          <RevenueChart s={totals} t={t} />
        </>
      )}
    </>
  );
}
