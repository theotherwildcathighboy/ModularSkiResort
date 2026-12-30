/*
 * src/hub/HistoryView.tsx - the History view: guests and money month by month, by ski season for long ranges.
 * The first page is the Today card (TodayCard) while the area has a day to show. Controls are local values (hubState.ts, nothing sent).
 * Everything comes from the history rows. Snow is never one number: the Attraction strip's hover names depth and run coverage.
 * Hover: one index shared by every chart of the view. One season's report is a page of its own (SeasonView); its row stands above the charts. The records (Records.tsx) end the page.
 * Panel file (gate R11): subscribes history$ (this view and SeasonView, so C# builds `history` only while one is shown), resorts$, selectedResort$.
 * Engine notes: EngineNotes/HistoryView.tsx.md
 */
import { useMemo, useState } from "react";
import type { ReactNode } from "react";
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import { history$, resorts$, sameEntity, selectedResort$ } from "../bindings";
import type { HistoryArea } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import { BarChart, HISTORY_COLOR, Legend, LineStrip, plotFor2Labels } from "./HistoryChart";
import type { ChartBehind, ChartSeries, ChartSlot } from "./HistoryChart";
import {
  HISTORY_RANGES, compareOf, effectiveRange, labelStep, lastKeyOf, linePoints, monthOfKey, netChange, niceMax, pctChange,
  rangeEnabled, seasonFirstKey, seasonIsOneYear, setSeasonFirstMonth0, sumAreas, windowOf, yearOfKey, yearOnYear,
} from "./historyRules";
import type { HistoryBucket, HistoryRange } from "./historyRules";
import { historyRange$, historyScope$, historyToday$ } from "./hubState";
import { HUB_FMT, HUB_LOC, monthName, monthShortName } from "./hubText";
import { Divider, InfoLine, LocText, NetNum, Num, PagePart, SignedNum, StableWidth, Tip, TipLines, cx, depthValue, numArg, useNumberSamples, useUnits } from "./parts";
import type { NumberSamples, TipLine } from "./parts";
import { Records } from "./Records";
import { currentResort, resortEntries } from "./resortData";
import { SeasonLink } from "./SeasonLink";
import { TodayCard, useTodayPageBreak } from "./TodayCard";
import styles from "./hub.module.scss";

const RANGE_LABEL: Readonly<Record<HistoryRange, LocEntry>> = {
  months12: HUB_LOC.historyRange12,
  seasonVs: HUB_LOC.historyRangeSeasons,
  bySeason: HUB_LOC.historyRangeBySeason,
};

function rangeTip(k: HistoryRange, t: Translate): JSX.Element | string {
  return k === "seasonVs" ? <LocText key="s" entry={HUB_FMT.historyTipRangeSeasons} args={{ MONTH: monthName(monthOfKey(seasonFirstKey(0)), t) }} />
    : t(k === "months12" ? HUB_LOC.historyTipRange12 : HUB_LOC.historyTipRangeBySeason);
}

/** Plot heights in rem: each chart, the attraction strip. Both charts are always drawn (there is no Guests /
*  Finances / Both segment and no check box on the strip). The pager (fit.tsx) puts the money chart on a second page if needed.
*  The charts own a page: the season row (28 rem) and both charts fit it at text scale 1 (the rem rule: any screen height). */
const H_TWO = 96, H_STRIP = 26;

function asRange(v: string): HistoryRange {
  return (HISTORY_RANGES as readonly string[]).includes(v) ? (v as HistoryRange) : "months12";
}

export const pad2 = (n: number): string => String(((n % 100) + 100) % 100).padStart(2, "0");

/** The bucket's name: "January 2027", "Ski season 2026/27", or "Ski season 2027" where the season starts in January. */
export function bucketTitle(b: HistoryBucket, t: Translate): JSX.Element {
  if (b.kind === "season" && seasonIsOneYear()) return <LocText entry={HUB_FMT.historySeasonYear} args={{ YEAR: String(b.key) }} />;
  if (b.kind === "season") return <LocText entry={HUB_FMT.historySeason} args={{ FROM: String(b.key), TO: pad2(b.key + 1) }} />;
  return <LocText entry={HUB_FMT.historyMonthYear} args={{ MONTH: monthName(monthOfKey(b.key), t), YEAR: String(yearOfKey(b.key)) }} />;
}

/** The axis labels: a short month (the year on January when the range spans more than a year). A season gets "25/26" ("2026" from January). */
export function axisLabels(buckets: readonly HistoryBucket[], t: Translate): string[] {
  const n = buckets.length;
  if (n === 0) return [];
  const step = labelStep(n, buckets[0].kind);
  return buckets.map((b, i) => {
    if (b.kind === "season" ? (n - 1 - i) % step !== 0 : monthOfKey(b.key) % step !== 0) return "";
    if (b.kind === "season") return seasonIsOneYear() ? String(b.key) : `${pad2(b.key)}/${pad2(b.key + 1)}`;
    const m = monthOfKey(b.key);
    return n > 12 && m === 0 ? String(yearOfKey(b.key)) : monthShortName(m, t);
  });
}

/** The bucket's state line for its tooltip (null for a whole bucket). */
export function stateLine(b: HistoryBucket, t: Translate): string | null {
  if (b.none && !b.current) return t(HUB_LOC.historyGap);
  if (b.current) return t(b.kind === "season" ? HUB_LOC.historyCurrentSeason : HUB_LOC.historyCurrent);
  if (b.partial) return t(b.kind === "season" ? HUB_LOC.historyPartialSeason : HUB_LOC.historyPartial);
  return null;
}

/** "{N} of 12 months · the average month" for a season drawn as its average, else nothing. */
function perMonthLine(b: HistoryBucket): TipLine {
  return b.perMonth > 0 ? <LocText key="pm" entry={HUB_FMT.historySeasonMonths} args={{ N: numArg(b.perMonth, Unit.Integer) }} /> : null;
}

function moneyCell(v: number, samples: NumberSamples, signed = true): JSX.Element {
  return <StableWidth samples={samples.money} align="end">{signed ? <SignedNum value={v} unit={Unit.Money} /> : <Num value={v} unit={Unit.Money} />}</StableWidth>;
}

function netCell(v: number, samples: NumberSamples): JSX.Element {
  return <StableWidth samples={samples.money} align="end"><NetNum value={v} /></StableWidth>;
}

/** One segmented control (the Trees tool's idiom): a flat Button per option, the chosen one `buttonOn`. */
export function Segment<K extends string>({ options, value, label, tip, enabled, onSelect }: {
  options: readonly K[];
  value: K;
  label: (k: K) => string;
  tip: (k: K) => ReactNode;
  enabled?: (k: K) => boolean;
  onSelect: (k: K) => void;
}): JSX.Element {
  return (
    <div className={styles.segment}>
      {options.map((k, i) => {
        const on = k === value;
        const ok = enabled ? enabled(k) : true;
        return (
          <Tip key={k} tip={tip(k)}>
            <Button
              focusKey={FOCUS_DISABLED}
              variant="flat"
              className={cx(styles.segButton, styles.histSeg, i > 0 && styles.histSegNext, on && styles.buttonOn)}
              disabled={!ok}
              selected={on}
              onSelect={() => { if (!on && ok) onSelect(k); }}
            >
              {label(k)}
            </Button>
          </Tip>
        );
      })}
    </div>
  );
}

/** A season drawn as its average month is faded only while it runs. The average already makes a partial season comparable,
*  and its tooltip still says "Partial" and "{N} of 12 months". */
export function slotsOf(buckets: readonly HistoryBucket[]): ChartSlot[] {
  return buckets.map((b) => ({ none: b.none, partial: b.perMonth > 0 ? b.current : b.partial, current: b.current, gap: b.gap }));
}

const pos = (v: number): number => (v > 0 ? v : 0);
const round = (v: number): number => Math.round(v);

export function HistoryView(): JSX.Element {
  const t = useT();
  const samples = useNumberSamples();
  const history = useValue(history$);
  if (history.length > 0) setSeasonFirstMonth0(history[0].seasonFirstMonth0);
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const scope = useValue(historyScope$);
  const rangeRaw = useValue(historyRange$);
  const inches = useUnits().depthImperial;   // snow depth in cm or inches (Options > Weather)
  const dayFirst = useValue(historyToday$);
  const todayBreak = useTodayPageBreak();   // no break after a summer Today card (TodayCard.useTodayPageBreak)
  const [hover, setHover] = useState(-1);
  const cur = currentResort(resortEntries(resorts), selected);
  const signRow = cur.row && !cur.isUnlinked ? cur.row : null;
  const area: HistoryArea | null = useMemo(() => {
    if (scope === "city") return sumAreas(history);
    if (!signRow) return null;
    return history.find((h) => h && sameEntity(h.sign, signRow.sign)) ?? null;
  }, [history, scope, signRow]);
  const range = effectiveRange(area, asRange(rangeRaw));
  const buckets = useMemo(() => windowOf(area, range), [area, range]);
  const compare = useMemo(() => compareOf(area, range), [area, range]);
  const yoy = useMemo(() => yearOnYear(area), [area]);
  // The attraction is per ski area. Whole city has no strip.
  const attraction = scope === "area";

  const scopeRow = (
    <div className={styles.histControls}>
      <Segment
        options={["area", "city"] as const}
        value={scope}
        label={(k) => t(k === "area" ? HUB_LOC.historyScopeArea : HUB_LOC.historyScopeCity)}
        tip={() => t(HUB_LOC.historyTipScope)}
        onSelect={(k) => historyScope$.update(k)}
      />
    </div>
  );
  const rangeRow = (
    <div className={styles.histControls}>
      <Segment
        options={HISTORY_RANGES}
        value={range}
        label={(k) => t(RANGE_LABEL[k])}
        tip={(k) => rangeEnabled(area, k) ? rangeTip(k, t) : <TipLines lines={[rangeTip(k, t), t(HUB_LOC.historyTipRangeOff)]} />}
        enabled={(k) => rangeEnabled(area, k)}
        onSelect={(k) => historyRange$.update(k)}
      />
    </div>
  );
  if (!area || buckets.length === 0) {
    const note = scope === "area" && cur.isUnlinked ? HUB_LOC.historyUnlinked : HUB_LOC.historyEmpty;
    return (
      <>
        <TodayCard />{/* a new area has its first day before its first recorded month */}
        {todayBreak && <div className={styles.pageBreak} />}
        <div className={styles.histView}>
          {scopeRow}
          {rangeRow}
          <div className={styles.histNote}>{t(note)}</div>
        </div>
      </>
    );
  }

  const plotH = H_TWO;
  const slots = slotsOf(buckets);
  // a hatched month (nothing recorded inside the area's range) has its legend entry while the window shows one
  const gapLegend = slots.some((x) => x.gap) ? [{ key: "g", color: "", label: t(HUB_LOC.historyGap), hatch: true }] : [];
  const labels = axisLabels(buckets, t);
  const b = (i: number): HistoryBucket => buckets[i];
  const hovered = hover >= 0 && hover < buckets.length ? buckets[hover] : null;
  const prev = compare && hover >= 0 && hover < compare.length ? compare[hover] : null;
  const head = (lines: TipLine[]): JSX.Element => <TipLines lines={lines} />;
  const beforeLine = (v: number | null, unit: Unit): TipLine => yoy.before
    ? <LocText key="b" entry={HUB_FMT.historyTipBefore} args={{
      MONTH: monthName(monthOfKey(yoy.before.key), t), YEAR: String(yearOfKey(yoy.before.key)), N: v === null ? "–" : numArg(v, unit, unit === Unit.Money),
    }} />
    : t(HUB_LOC.historyGap);
  // "This season vs last": the hovered month's figure a season earlier (or "Nothing recorded").
  const prevLine = (v: (x: HistoryBucket) => number, unit: Unit): TipLine => {
    if (!prev) return null;
    if (prev.none) return <LocText key="ls" entry={HUB_FMT.historyTipBefore} args={{
      MONTH: monthName(monthOfKey(prev.key), t), YEAR: String(yearOfKey(prev.key)), N: t(HUB_LOC.historyGap),
    }} />;
    return <LocText key="ls" entry={HUB_FMT.historyTipBefore} args={{
      MONTH: monthName(monthOfKey(prev.key), t), YEAR: String(yearOfKey(prev.key)), N: numArg(round(v(prev)), unit, unit === Unit.Money),
    }} />;
  };
  // The headline names the month it compares with, "vs Jan 2026" (a year before the last whole month).
  // no comparison without last season's month (the pair of dashes read as a broken figure); no whole month yet: "No data yet"
  const vsCell = yoy.now && yoy.before ? (
    <div className={styles.histVs}>
      <LocText entry={HUB_FMT.historyVs} args={{ MONTH: monthShortName(monthOfKey(yoy.now.key - 12), t), YEAR: String(yearOfKey(yoy.now.key - 12)) }} />
    </div>
  ) : null;
  const pctCell = (p: number | null): JSX.Element => (
    <div className={styles.histPct}>
      <StableWidth samples={samples.percent} align="end">{p === null ? "–" : <SignedNum value={p} unit={Unit.Percentage} />}</StableWidth>
    </div>
  );
  const changeCell = (c: number | null): JSX.Element => (
    <div className={styles.histPct}>{moneyCell(c === null ? NaN : c, samples)}</div>
  );

  // ---- scales (shared gutter width: every label of the view sizes every gutter)
  let gMax = 0, mUp = 0, mDown = 0, aMax = 0;
  const all = compare ? [...buckets, ...compare] : buckets;
  for (const x of all) {
    if (x.none) continue;
    gMax = Math.max(gMax, x.guests, x.skiDays);
    mUp = Math.max(mUp, x.income, x.net);
    mDown = Math.max(mDown, x.costs, -x.net);
  }
  for (const x of buckets) aMax = Math.max(aMax, x.attraction);
  const gTop = niceMax(gMax);
  const mTop = mUp > 0 ? niceMax(mUp) : 0, mBottom = mDown > 0 ? niceMax(mDown) : 0;
  const aTop = niceMax(aMax);
  const gTopLabel = <Num value={gTop} unit={Unit.Integer} />;
  const mTopLabel = <Num value={mTop} unit={Unit.Money} />;
  const mBottomLabel = <SignedNum value={-mBottom} unit={Unit.Money} />;
  const aTopLabel = <Num value={aTop} unit={Unit.Integer} />;
  const sizers: ReactNode[] = [
    gTopLabel, mTop > 0 && mTopLabel, mBottom > 0 && mBottomLabel,
    attraction && aTopLabel, "0",
  ].filter((x) => !!x) as ReactNode[];

  // ---- Guests
  const guestUp: ChartSeries[] = [
    { key: "t", color: HISTORY_COLOR.tourists, value: (i) => b(i).tourists },
    { key: "r", color: HISTORY_COLOR.residents, value: (i) => b(i).residents },
  ];
  const skiPick = (x: HistoryBucket): number => (x.skiDays >= 0 ? x.skiDays : NaN);
  const skiLine = { key: "s", color: HISTORY_COLOR.skiDays, points: linePoints(buckets, skiPick) };
  const guestBehind: ChartBehind | null = compare
    ? { up: compare.map((x) => (x.none ? NaN : x.guests)), down: [], line: { key: "ps", color: HISTORY_COLOR.lastSeason, points: linePoints(compare, skiPick) } }
    : null;
  const guestTip = hovered
    ? head([bucketTitle(hovered, t), stateLine(hovered, t), perMonthLine(hovered),
      !hovered.none && { label: t(HUB_LOC.historyGuests), value: <Num value={round(hovered.guests)} unit={Unit.Integer} /> },
      !hovered.none && { label: t(HUB_LOC.historyTourists), value: <Num value={round(hovered.tourists)} unit={Unit.Integer} /> },
      !hovered.none && { label: t(HUB_LOC.historyResidents), value: <Num value={round(hovered.residents)} unit={Unit.Integer} /> },
      !hovered.none && { label: t(HUB_LOC.historySkiDays), value: hovered.skiDays >= 0 ? <Num value={round(hovered.skiDays)} unit={Unit.Integer} /> : "–" },
      hovered.perMonth > 0 && { label: t(HUB_LOC.historySeasonTotal), value: <Num value={round(hovered.totalGuests)} unit={Unit.Integer} /> },
      prevLine((x) => x.guests, Unit.Integer),
    ])
    : t(HUB_LOC.historyTipChart);
  const guestsBlock = (
    <>
      <InfoLine
        header
        // a keep block (fit.tsx keepTailClass): the header never stands alone at a page's end without its chart
        className={styles.pagerKeepTail}
        // "last month" (the last full month), never a past month's name on this month's page ("GUESTS, JUNE" on a July page)
        label={yoy.now ? t(HUB_LOC.historyHeadGuests) : t(HUB_LOC.historyGuests)}
        value={yoy.now ? (
          <div className={styles.histHeadValue}>
            <StableWidth samples={samples.count} align="end"><Num value={yoy.now.guests} unit={Unit.Integer} /></StableWidth>
            {yoy.before && pctCell(pctChange(yoy.now.guests, yoy.before.guests))}
            {vsCell}
          </div>
        ) : <div className={styles.histHeadValue}>{t(HUB_LOC.historyNoData)}</div>}
        tip={head([t(HUB_LOC.historyTipYoy), beforeLine(yoy.before ? yoy.before.guests : null, Unit.Integer)])}
      />
      <BarChart slots={slots} up={guestUp} down={[]} line={skiLine} behind={guestBehind} scale={{ top: gTop, bottom: 0 }} height={plotH}
        hover={hover} onHover={setHover} topLabel={gTopLabel} bottomLabel={null} sizers={sizers} axis={labels} tip={guestTip} />
      <Legend items={[
        { key: "t", color: HISTORY_COLOR.tourists, label: t(HUB_LOC.historyTourists) },
        { key: "r", color: HISTORY_COLOR.residents, label: t(HUB_LOC.historyResidents) },
        { key: "s", color: HISTORY_COLOR.skiDays, label: t(HUB_LOC.historySkiDays), line: true },
        ...(compare ? [{ key: "ls", color: HISTORY_COLOR.lastSeasonBar, label: t(HUB_LOC.historyLastSeason) }] : []),
        ...gapLegend,
      ]} />
    </>
  );

  // ---- Finances (income up, costs down, the net as a line, every part in the tooltip)
  const incomeUp: ChartSeries[] = [{ key: "i", color: HISTORY_COLOR.income, value: (i) => pos(b(i).income) }];
  const costsDown: ChartSeries[] = [{ key: "c", color: HISTORY_COLOR.costs, value: (i) => pos(b(i).costs) }];
  const netPick = (x: HistoryBucket): number => x.net;
  const netLine = { key: "n", color: HISTORY_COLOR.net, points: linePoints(buckets, netPick) };
  const moneyBehind: ChartBehind | null = compare
    ? {
      up: compare.map((x) => (x.none ? NaN : pos(x.income))), down: compare.map((x) => (x.none ? NaN : pos(x.costs))),
      line: { key: "pn", color: HISTORY_COLOR.lastSeason, points: linePoints(compare, netPick) },
    }
    : null;
  const money = (label: LocEntry, v: number): TipLine => ({ label: t(label), value: <SignedNum value={round(v)} unit={Unit.Money} /> });
  const moneyTip = hovered
    ? head([bucketTitle(hovered, t), stateLine(hovered, t), perMonthLine(hovered),
      !hovered.none && money(HUB_LOC.historyIncome, hovered.income),
      !hovered.none && money(HUB_LOC.historyTickets, hovered.ticketIncome),
      !hovered.none && money(HUB_LOC.historyLodge, hovered.lodgeIncome),
      !hovered.none && money(HUB_LOC.historyPasses, hovered.passIncome),
      !hovered.none && money(HUB_LOC.historyLessons, hovered.lessonIncome),
      !hovered.none && money(HUB_LOC.historyCosts, -hovered.costs),
      !hovered.none && money(HUB_LOC.historyLifts, -hovered.liftCost),
      !hovered.none && money(HUB_LOC.historyRuns, -hovered.runCost),
      !hovered.none && { label: t(HUB_LOC.historyStaff), value: hovered.staffCost >= 0 ? <SignedNum value={-round(hovered.staffCost)} unit={Unit.Money} /> : "–" },
      !hovered.none && money(HUB_LOC.historyNet, hovered.net),
      hovered.perMonth > 0 && money(HUB_LOC.historySeasonTotal, hovered.totalNet),
      prevLine((x) => x.net, Unit.Money),
    ])
    : head([t(HUB_LOC.historyTipChart), t(HUB_LOC.historyTipStaff)]);
  const moneyBlock = (
    <>
      <InfoLine
        header
        // a keep block, as the guests header: the Net header at a page's end read as "the chart is missing"
        className={styles.pagerKeepTail}
        label={yoy.now ? t(HUB_LOC.historyHeadNet) : t(HUB_LOC.historyNet)}
        value={yoy.now ? (
          <div className={styles.histHeadValue}>
            {netCell(yoy.now.net, samples)}
            {yoy.before && changeCell(netChange(yoy))}
            {vsCell}
          </div>
        ) : <div className={styles.histHeadValue}>{t(HUB_LOC.historyNoData)}</div>}
        // the month's income parts and costs: a month with no guests can still earn (season passes sell before the season)
        tip={head([t(HUB_LOC.historyTipYoy), beforeLine(yoy.before ? yoy.before.net : null, Unit.Money),
          !!yoy.now && money(HUB_LOC.historyTickets, yoy.now.ticketIncome), !!yoy.now && money(HUB_LOC.historyLodge, yoy.now.lodgeIncome),
          !!yoy.now && money(HUB_LOC.historyPasses, yoy.now.passIncome), !!yoy.now && money(HUB_LOC.historyLessons, yoy.now.lessonIncome),
          !!yoy.now && money(HUB_LOC.historyCosts, -yoy.now.costs)])}
      />
      <BarChart slots={slots} up={incomeUp} down={costsDown} line={netLine} behind={moneyBehind} scale={{ top: mTop, bottom: mBottom }}
        height={plotH} hover={hover} onHover={setHover} topLabel={mTopLabel} bottomLabel={mBottomLabel} sizers={sizers} axis={labels} tip={moneyTip} />
      <Legend items={[
        { key: "i", color: HISTORY_COLOR.income, label: t(HUB_LOC.historyIncome) },
        { key: "c", color: HISTORY_COLOR.costs, label: t(HUB_LOC.historyCosts) },
        { key: "n", color: HISTORY_COLOR.net, label: t(HUB_LOC.historyNet), line: true },
        ...(compare ? [{ key: "ls", color: HISTORY_COLOR.lastSeasonBar, label: t(HUB_LOC.historyLastSeason) }] : []),
        ...gapLegend,
      ]} />
    </>
  );

  // ---- Attraction strip (own scale: never a second axis on a chart, area scope only)
  const attrTip = hovered
    ? head([bucketTitle(hovered, t), stateLine(hovered, t),
      !hovered.none && { label: t(HUB_LOC.historyAttraction), value: hovered.attraction >= 0 ? <Num value={round(hovered.attraction)} unit={Unit.Integer} /> : "–" },
      // The month's snow, always the two numbers together (one may read "–" for a month stored before snow was recorded)
      ...(!hovered.none && (hovered.snowDepthCm >= 0 || hovered.snowPct >= 0) ? [
        { label: t(HUB_LOC.mountainSnowDepth), value: hovered.snowDepthCm < 0 ? "–" : inches
          ? <LocText entry={HUB_FMT.snowDepthIn} args={{ DEPTH: numArg(depthValue(round(hovered.snowDepthCm), true), Unit.Integer) }} />
          : <LocText entry={HUB_FMT.snowDepth} args={{ DEPTH: numArg(round(hovered.snowDepthCm), Unit.Integer) }} /> },
        { label: t(HUB_LOC.mountainSnowCover), value: hovered.snowPct >= 0 ? <Num value={round(hovered.snowPct)} unit={Unit.Percentage} /> : "–" },
      ] : [])])
    : t(HUB_LOC.historyTipAttraction);
  const attractionBlock = attraction ? (
    <>
      <LineStrip slots={slots} line={{ key: "a", color: HISTORY_COLOR.attraction, points: linePoints(buckets, (x) => (x.attraction >= 0 ? x.attraction : NaN)) }}
        top={aTop} height={plotFor2Labels(H_STRIP)} hover={hover} onHover={setHover} topLabel={aTopLabel} sizers={sizers} tip={attrTip} />
      <Legend items={[{ key: "a", color: HISTORY_COLOR.attraction, label: t(HUB_LOC.historyAttraction), line: true }]} />
    </>
  ) : null;

  // Flat rows (no wrapper), so the view pager (fit.tsx) can put the money chart on a second page at a large text scale.
  return (
    <>
      {/* Today on the mountain is the first page (nothing while the area has no day to show), then a page break */}
      {dayFirst && <TodayCard />}
      {dayFirst && todayBreak && <div className={styles.pageBreak} />}
      {/* The view's named parts (PagePart, the pager's forward button) */}
      <PagePart name={t(HUB_LOC.pageHistoryGuests)} />
      {/* in summer the row follows the day's events on one page: a line keeps it apart from them */}
      {dayFirst && !todayBreak && <Divider />}
      {signRow && <SeasonLink sign={signRow.sign} t={t} />}
      {scopeRow}
      {rangeRow}
      {guestsBlock}
      {moneyBlock && <PagePart name={t(HUB_LOC.pageHistoryMoney)} />}
      {moneyBlock}
      {attractionBlock && <PagePart name={t(HUB_LOC.pageHistoryAttraction)} />}
      {attractionBlock}
      <Records sign={scope === "city" || !signRow ? null : signRow.sign} nowKey={lastKeyOf(area)} inches={inches} t={t} />
    </>
  );
}
