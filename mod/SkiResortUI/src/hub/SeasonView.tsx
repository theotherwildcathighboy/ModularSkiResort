/*
 * src/hub/SeasonView.tsx - one ski season of a ski area: its result, its year as a chart, what to improve (C# SeasonReportRules), its totals
 * against the season before, the skiing, and the money. The arrows in the head step through the seasons on record.
 * The totals come from the history rows, the findings and the lift hours from seasonReport. The rows are flat, so the pager may split them.
 * After its end the season's card stands in place of all that until the player closes it (SeasonCard.tsx).
 * Panel file (gate R11): subscribes history$, seasonReport$, resorts$, selectedResort$, lifts$, hiddenHints$.
 * Engine notes: EngineNotes/SeasonView.tsx.md
 */
import { Fragment, useEffect, useMemo, useState } from "react";
import type { ReactNode } from "react";
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import { NULL_ENTITY, SEASON_FINDING, hiddenHints$, history$, hubTriggers, lifts$, records$, resorts$, sameEntity, seasonReport$, selectedResort$ } from "../bindings";
import type { LiftRow, SeasonFinding } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import { BarChart, HISTORY_COLOR, HISTORY_RGB, Legend } from "./HistoryChart";
import type { ChartBehind, ChartSeries } from "./HistoryChart";
import { Segment, axisLabels, bucketTitle, pad2, slotsOf, stateLine } from "./HistoryView";
import {
  compareSeason, liftHours, linePoints, monthBuckets, monthOfKey, monthSpan, niceMax, pctChange, seasonFirstKey, seasonIsOneYear, seasonTotals, seasonsOf,
  setSeasonFirstMonth0, sumAreas, yearChartHeight, yearOfKey,
} from "./historyRules";
import type { HistoryBucket, SeasonTotals } from "./historyRules";
import { HUB_ICON } from "./hubIcons";
import { ICON_NO_POWER } from "./hubRules";
import { textScale } from "./iconKey";
import { historyBack$, historyToday$, seasonCard$, seasonPick$, view$, viewRoom$ } from "./hubState";
import { HUB_FMT, HUB_LOC, monthName } from "./hubText";
import { AssetIcon, Glyph, InfoLine, LocText, Num, PagePart, SignedNum, StableWidth, Tip, TipLines, cx, numArg, useNumberSamples } from "./parts";
import type { NumberSamples, TipLine } from "./parts";
import { currentResort, resortEntries } from "./resortData";
import { RevenueChart } from "./RevenueChart";
import { SeasonCard } from "./SeasonCard";
import { SeasonName, seasonReportOf } from "./SeasonLink";
import { CARD_HINT, cardSeason, seasonCardOf } from "./starRules";
import styles from "./hub.module.scss";

const DASH = "–";
const round = (v: number): number => Math.round(v);
const pos = (v: number): number => (v > 0 ? v : 0);
/** A season's short name: "2027/28", or "2027" where the season starts in January. */
export const seasonShort = (season: number): string => (seasonIsOneYear() ? String(season) : `${season}/${pad2(season + 1)}`);

export const FINDING_ICON: Readonly<Record<number, string>> = {
  [SEASON_FINDING.EndEarlier]: "Media/Game/Icons/Calendar.svg",
  [SEASON_FINDING.OpenLater]: "Media/Game/Icons/Calendar.svg",
  [SEASON_FINDING.LiftNoTrail]: HUB_ICON.lift.src,
  [SEASON_FINDING.DepotNoLine]: "Media/Game/Icons/BusLine.svg",
  [SEASON_FINDING.LiftNoPower]: ICON_NO_POWER,
};

/** The head: the season's name between two arrows, and its result at the right. An arrow without a season on its side is dim and does nothing. */
function SeasonHead({ season, first, last, net, onPick, t }: {
  season: number; first: number; last: number; net: number | null; onPick: (s: number) => void; t: Translate;
}): JSX.Element {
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
      {net !== null && (
        <Tip tip={t(HUB_LOC.historyNet)}>
          <div className={styles.seasonHeadNet} style={{ color: `rgb(${net < 0 ? HISTORY_RGB.costs : HISTORY_RGB.income})` }}><SignedNum value={round(net)} unit={Unit.Money} /></div>
        </Tip>
      )}
    </div>
  );
}

/** The year: income up, costs down, the net as a line, the bars of the season before in gray behind (one line only: a gray one beside it is noise). */
function YearChart({ now, before, season, height, samples, t }: {
  now: readonly HistoryBucket[]; before: readonly HistoryBucket[] | null; season: number; height: number; samples: NumberSamples; t: Translate;
}): JSX.Element {
  const [hover, setHover] = useState(-1);
  let up = 0, down = 0;
  for (const x of before ? [...now, ...before] : now) {
    if (x.none) continue;
    up = Math.max(up, x.income, x.net);
    down = Math.max(down, x.costs, -x.net);
  }
  const top = up > 0 ? niceMax(up, true) : 0, bottom = down > 0 ? niceMax(down, true) : 0;
  const topLabel = <Num value={top} unit={Unit.Money} />, bottomLabel = <SignedNum value={-bottom} unit={Unit.Money} />;
  const income: ChartSeries[] = [{ key: "i", color: HISTORY_COLOR.income, value: (i) => pos(now[i].income) }];
  const costs: ChartSeries[] = [{ key: "c", color: HISTORY_COLOR.costs, value: (i) => pos(now[i].costs) }];
  const net = (x: HistoryBucket): number => x.net;
  const behind: ChartBehind | null = before ? {
    up: before.map((x) => (x.none ? NaN : pos(x.income))), down: before.map((x) => (x.none ? NaN : pos(x.costs))),
    line: null,
  } : null;
  const h = hover >= 0 && hover < now.length ? now[hover] : null;
  const prev = before && h ? before[hover] : null;
  const money = (label: LocEntry, v: number): TipLine => ({ label: t(label), value: <StableWidth samples={samples.money} align="end"><SignedNum value={round(v)} unit={Unit.Money} /></StableWidth> });
  const last = prev && !prev.none && <LocText key="ls" entry={HUB_FMT.historyTipBefore} args={{
    MONTH: monthName(monthOfKey(prev.key), t), YEAR: String(yearOfKey(prev.key)), N: numArg(round(prev.net), Unit.Money, true) }} />;
  // a month still to come has only last season's net; "Nothing recorded" is for a gap in the record
  const tip = !h ? t(HUB_LOC.historyTipChart) : <TipLines lines={h.none ? [bucketTitle(h, t), (h.gap || h.current) && stateLine(h, t), last] : [
    bucketTitle(h, t), stateLine(h, t),
    { label: t(HUB_LOC.historyGuests), value: <Num value={round(h.guests)} unit={Unit.Integer} /> },
    money(HUB_LOC.historyIncome, h.income), money(HUB_LOC.historyCosts, -h.costs), money(HUB_LOC.historyNet, h.net), last,
  ]} />;
  const slots = slotsOf(now);
  return (
    <>
      <BarChart slots={slots} up={income} down={costs} line={{ key: "n", color: HISTORY_COLOR.net, points: linePoints(now, net) }} behind={behind} scale={{ top, bottom }}
        height={height} hover={hover} onHover={setHover} topLabel={topLabel} bottomLabel={bottomLabel} sizers={[topLabel, bottomLabel, "0"]} axis={axisLabels(now, t)} tip={tip} />
      <Legend items={[
        { key: "i", color: HISTORY_COLOR.income, label: t(HUB_LOC.historyIncome) },
        { key: "c", color: HISTORY_COLOR.costs, label: t(HUB_LOC.historyCosts) },
        { key: "n", color: HISTORY_COLOR.net, label: t(HUB_LOC.historyNet), line: true },
        ...(before ? [{ key: "ls", color: HISTORY_COLOR.lastSeasonBar, label: seasonShort(season - 1) }] : []),
        ...(slots.some((x) => x.gap) ? [{ key: "g", color: "", label: t(HUB_LOC.historyGap), hatch: true }] : []),
      ]} />
    </>
  );
}

/** One total: label, the value, the change against the season before. A StableWidth cell each: the changes share the widest one, so the values stand in one column. */
function TotalRow({ label, value, change, tip, wide, wideChange }: {
  label: string; value: JSX.Element | string; change: JSX.Element | string; tip: ReactNode; wide: readonly string[]; wideChange: readonly string[];
}): JSX.Element {
  return (
    <Tip tip={tip}>
      <div className={styles.infoLine}>
        <div className={styles.infoLabel}>{label}</div>
        <StableWidth samples={wide} align="end" className={styles.valueCell}>{value}</StableWidth>
        <div className={styles.histSeasonChange}><StableWidth samples={wideChange} align="end">{change}</StableWidth></div>
      </div>
    </Tip>
  );
}

/** What the season before compares with. */
function Totals({ s, samples, t }: { s: SeasonTotals; samples: NumberSamples; t: Translate }): JSX.Element {
  const { now, nowWhole: whole, before } = s;
  const cmp = !!whole && !!before;
  const pct = (a: number, b: number): JSX.Element | string => {
    const p = cmp ? pctChange(a, b) : null;
    return p === null ? DASH : <SignedNum value={p} unit={Unit.Percentage} />;
  };
  const tipOf = (label: LocEntry, v: number | null, unit: Unit): ReactNode => <TipLines lines={[t(label),
    cmp && v !== null && <LocText key="b" entry={HUB_FMT.historySeasonBefore} args={{ N: numArg(round(v), unit, unit === Unit.Money) }} />]} />;
  const name = (key: number): string => monthName(monthOfKey(key), t);
  const netDiff = cmp && whole && before ? whole.net - before.net : null;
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
      <TotalRow label={t(HUB_LOC.historyNet)} wideChange={samples.money} wide={samples.money} value={<SignedNum value={round(now.net)} unit={Unit.Money} />}
        change={netDiff === null ? DASH : <SignedNum value={round(netDiff)} unit={Unit.Money} />}
        tip={tipOf(HUB_LOC.historyNet, before ? before.net : null, Unit.Money)} />
      <TotalRow label={t(HUB_LOC.historyGuests)} wideChange={samples.money} wide={samples.count} value={<Num value={round(now.guests)} unit={Unit.Integer} />}
        change={pct(whole ? whole.guests : 0, before ? before.guests : 0)} tip={tipOf(HUB_LOC.historyGuests, before ? before.guests : null, Unit.Integer)} />
      <TotalRow label={t(HUB_LOC.historySkiDays)} wideChange={samples.money} wide={samples.count} value={now.skiDays >= 0 ? <Num value={round(now.skiDays)} unit={Unit.Integer} /> : DASH}
        change={whole && before && whole.skiDays >= 0 && before.skiDays >= 0 ? pct(whole.skiDays, before.skiDays) : DASH}
        tip={tipOf(HUB_LOC.historySkiDays, before && before.skiDays >= 0 ? before.skiDays : null, Unit.Integer)} />
    </>
  );
}

/** The skiing of the season: its best month, its first and last month, and how much of the lift hours the lifts were open. */
function Skiing({ s, hours, t }: { s: SeasonTotals; hours: ReturnType<typeof liftHours>; t: Translate }): JSX.Element {
  const best = s.best;
  const name = (key: number): string => monthName(monthOfKey(key), t);
  return (
    <>
      <InfoLine header className={styles.pagerKeepTail} label={t(HUB_LOC.seasonSkiing)} />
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
    </>
  );
}

/** The money of an average ticket, under the parts of the income. */
function AverageTicket({ s, t }: { s: SeasonTotals; t: Translate }): JSX.Element {
  const paid = s.now.ticketsPaid;
  return (
    <InfoLine
      label={t(HUB_LOC.historyAvgTicket)}
      value={paid > 0 ? <Num value={round(s.now.ticketIncome / paid)} unit={Unit.Money} /> : DASH}
      tip={<LocText entry={HUB_FMT.historyAvgTicketTip} args={{ N: numArg(round(paid), Unit.Integer) }} />}
    />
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

/** What a finding saw. */
export function findingFact(f: SeasonFinding, lifts: readonly LiftRow[], t: Translate): JSX.Element {
  const months = monthsArg(f.monthMask, t);
  const lift = lifts.find((l) => sameEntity(l.entity, f.lift)), LIFT = lift ? lift.name : t(HUB_LOC.todaySomeLift);
  switch (f.kind) {
    case SEASON_FINDING.LiftNoTrail: return <LocText entry={HUB_FMT.seasonFindLift} args={{ LIFT, MONTHS: months }} />;
    case SEASON_FINDING.LiftNoPower: return <LocText entry={HUB_FMT.seasonFindNoPower} args={{ LIFT, MONTHS: months }} />;
    case SEASON_FINDING.DepotNoLine: return <LocText entry={HUB_FMT.seasonFindDepot} args={{ MONTHS: months }} />;
    default: return f.guests > 0 ? <LocText entry={HUB_FMT.seasonFindFew} args={{ MONTHS: months, N: numArg(f.guests, Unit.Integer) }} />
      : <LocText entry={HUB_FMT.seasonFindNone} args={{ MONTHS: months }} />;
  }
}

/** What to change. Only new dates name a saving: snow guns and a bus line cost money. */
export function findingLever(f: SeasonFinding, t: Translate): JSX.Element | string {
  const money = numArg(f.worth, Unit.Money);
  switch (f.kind) {
    case SEASON_FINDING.LiftNoTrail: return t(HUB_LOC.seasonFindGuns);
    case SEASON_FINDING.LiftNoPower: return t(HUB_LOC.seasonFindPower);
    case SEASON_FINDING.DepotNoLine: return t(HUB_LOC.seasonFindBus);
    case SEASON_FINDING.EndEarlier: return <LocText entry={HUB_FMT.seasonFindEnd} args={{ MONEY: money, MONTH: monthName(f.month, t) }} />;
    default: return <LocText entry={HUB_FMT.seasonFindOpen} args={{ MONEY: money, MONTH: monthName(f.month, t) }} />;
  }
}

/** One finding: the fact and what it cost (a lift without power: not known, so nothing), then the change. */
function FindingRow({ f, lifts, t }: { f: SeasonFinding; lifts: readonly LiftRow[]; t: Translate }): JSX.Element {
  return (
    <div className={styles.seasonFind}>
      <AssetIcon src={FINDING_ICON[f.kind] ?? FINDING_ICON[SEASON_FINDING.EndEarlier]} className={styles.seasonFindIcon} />
      <div className={styles.seasonFindText}>
        <div className={styles.seasonFindFact}>
          <div className={styles.seasonFindWhat}>{findingFact(f, lifts, t)}</div>
          {f.cost > 0 && <div className={styles.seasonFindCost}><SignedNum value={-f.cost} unit={Unit.Money} /></div>}
        </div>
        <div className={styles.seasonFindLever}>{findingLever(f, t)}</div>
      </div>
    </div>
  );
}

/** The season on one card (SeasonCard.tsx). */
function CardLink({ season, t }: { season: number; t: Translate }): JSX.Element {
  return (
    <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.infoLine, styles.foldRow, styles.seasonLink) }} onSelect={() => seasonCard$.update(season)}>
      <div className={styles.infoLabel}>{t(HUB_LOC.cardTitle)}</div>
      <Glyph src="Media/Glyphs/ThickStrokeArrowRight.svg" className={styles.seasonLinkMark} />
    </Button>
  );
}

/** The months of all seasons are one page further. */
function HistoryLink({ t }: { t: Translate }): JSX.Element {
  return (
    <Tip tip={t(HUB_LOC.tileTipHistory)}>
      <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.infoLine, styles.foldRow, styles.seasonLink) }}
        onSelect={() => { historyBack$.update("season"); historyToday$.update(false); view$.update("history"); }}>
        <div className={styles.infoLabel}>{t(HUB_LOC.tileHistory)}</div>
        <Glyph src="Media/Glyphs/ThickStrokeArrowRight.svg" className={styles.seasonLinkMark} />
      </Button>
    </Tip>
  );
}

export function SeasonView(): JSX.Element {
  const t = useT();
  const samples = useNumberSamples();
  const history = useValue(history$);
  if (history.length > 0) setSeasonFirstMonth0(history[0].seasonFirstMonth0);
  const reports = useValue(seasonReport$);
  const records = useValue(records$);
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const lifts = useValue(lifts$);
  const pick = useValue(seasonPick$);
  const room = useValue(viewRoom$);
  const [city, setCity] = useState(false);
  const [closed, setClosed] = useState(-1);
  const asked = useValue(seasonCard$);
  useEffect(() => () => seasonCard$.update(-1), []);   // a view switch closes the card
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
  const card = useMemo(() => (!city && report && season >= 0 && season <= report.over ? seasonCardOf(area, season, report.watch, records) : null), [area, city, report, season, records]);
  const hidden = useValue(hiddenHints$).find((x) => x && sameEntity(x.sign, sign ?? NULL_ENTITY));
  const news = city ? null : cardSeason(area, report), isNews = !!news && news.season === season;
  const waits = isNews && pick < 0 && !(hidden && hidden.ids.indexOf(CARD_HINT) >= 0) && closed !== season;
  const findings = !city && report && report.over === season ? [...report.noPower, ...report.findings] : [];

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
  if (card && sign && cur.row && (asked === season || waits)) {
    return <SeasonCard sign={sign} name={cur.row.name} card={card} watch={report ? report.watch : []} t={t} onClose={() => {
      seasonCard$.update(-1);
      setClosed(season);
      if (isNews) hubTriggers.hideHint(sign, CARD_HINT, -1);
    }} />;
  }
  return (
    <>
      <PagePart name={t(HUB_LOC.pageSeasonYear)} />
      {range && <SeasonHead season={season} first={range.first} last={range.last} net={totals ? totals.now.net : null}
        onPick={(s) => seasonPick$.update(s)} t={t} />}
      {scope}
      {!totals ? <div className={styles.histNote}>{t(!sign && !city ? HUB_LOC.historyUnlinked : HUB_LOC.historyEmpty)}</div> : (
        <>
          <YearChart now={year} before={before} season={season} height={yearChartHeight(room, textScale(), history.length > 1, findings.length, hours ? 3 : 2, card ? 2 : 1)}
            samples={samples} t={t} />
          {card && <CardLink season={season} t={t} />}
          <HistoryLink t={t} />
          {/* No keep block: at a large text scale the first lines stay under the chart, on the first page */}
          {findings.length > 0 && (
            <>
              <PagePart name={t(HUB_LOC.seasonFindings)} />
              <InfoLine header label={t(HUB_LOC.seasonFindings)} tip={t(HUB_LOC.seasonFindingsTip)} />
              {findings.map((f, i) => (
                <Fragment key={i}>
                  {/* a page that starts at a later line is still named after these lines */}
                  {i > 0 && <PagePart name={t(HUB_LOC.seasonFindings)} />}
                  <FindingRow f={f} lifts={lifts} t={t} />
                </Fragment>
              ))}
            </>
          )}
          <PagePart name={t(HUB_LOC.seasonTotals)} />
          <Totals s={totals} samples={samples} t={t} />
          <PagePart name={t(HUB_LOC.seasonSkiing)} />
          <Skiing s={totals} hours={hours} t={t} />
          <PagePart name={t(HUB_LOC.pageHistoryMoney)} />
          <RevenueChart s={totals} t={t} />
          <AverageTicket s={totals} t={t} />
        </>
      )}
    </>
  );
}
