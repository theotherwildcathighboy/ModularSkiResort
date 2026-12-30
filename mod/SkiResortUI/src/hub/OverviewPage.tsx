/*
 * src/hub/OverviewPage.tsx - the hub's first page: what needs a look, this month against the last one, and the ski season.
 * Each month row opens in place with the reason and the way to its page. The attraction's own page (AttractionView.tsx) is one click further.
 * An area without a lift, a trail or a lodge shows the first steps (FirstSteps.tsx) instead of numbers it does not have. In a city without a skier so
 * far they stay until somebody rides a lift.
 * Not linked: the Mountain section and the note, as on the attraction's page (UnlinkedArea).
 * The numbers are C#'s, the choices are overviewRules.ts. Panel file (gate R11): subscribes resorts$, selectedResort$, resortLive$, lifts$, liftRiders$,
 * problems$, city$, build$, operations$, history$, guide$, seasonReport$, folds$. SyncLine / SyncCard subscribe sync$.
 * Engine notes: EngineNotes/OverviewPage.tsx.md
 */
import { useEffect, useMemo } from "react";
import type { ReactNode } from "react";
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import {
  AVALANCHE_MORNING, PROBLEM, avalancheMornings$, build$, city$, guide$, history$, hubTriggers, liftRiders$, lifts$, operations$, problems$, resortLive$, resorts$, sameEntity, seasonReport$, selectedResort$, snowLoads$,
} from "../bindings";
import type { Entity } from "cs2/utils";
import type { CityStats, LiftRow, ProblemRow, ResortLive, ResortRow } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import { UnlinkedArea } from "./AttractionView";
import { guestLossShown, operationsAreaOf, snowmakingMisses } from "./buildingRules";
import { BUILD_ITEM_ICON, findBuildItem } from "./buildItems";
import { FirstSteps } from "./FirstSteps";
import { compareSeason, lastKeyOf, monthBuckets, seasonFirstKey, setSeasonFirstMonth0 } from "./historyRules";
import type { HistoryBucket } from "./historyRules";
import {
  bandRowsOf, bandRowsListed, dangerShown, factorRowsOf, foldBandRows, liftsIdleNow, liveOf, netRowShown, netRows, nightLiftIds, passFold,
  passesShown, planOf, planWindow, priceTurnedShown, todaySummer, trailsBySnow, trailsOf,
} from "./hubRules";
import type { NetRowId } from "./hubRules";
import { folds$, foldLast$, isFoldOpen, seasonPick$, syncCardOpen$, toggleFold, view$ } from "./hubState";
import type { HubView } from "./hubState";
import { HUB_FMT, HUB_LOC, monthName } from "./hubText";
import {
  bareLoads, firstSteps, largestCost, liftDone, loadsOf, lookRows, monthKnown, morningsOf, offSeasonNow, otherAreaFaults, scoreWhy, skierWait, stepProblem, stepsMissing, stepsShown,
} from "./overviewRules";
import {
  Act, AssetIcon, FlexBar, Glyph, InfoLine, LocText, Num, PagePart, SignedNum, StableWidth, Tip, TipLines, cx, numArg, useNumberSamples,
} from "./parts";
import { currentResort, liftsOf, resortEntries } from "./resortData";
import { NewsView } from "./NewsView";
import { SeasonLink, seasonReportOf } from "./SeasonLink";
import { SeasonNet } from "./SeasonNet";
import { SeenDelta, SeenValue, useSeen } from "./SeenNum";
import { GLYPH_FOLD_CLOSED, GLYPH_FOLD_OPEN } from "./fit";
import { ResortStars } from "./ResortStars";
import { SeasonGoals } from "./SeasonGoals";
import { cardSeason } from "./starRules";
import { SyncCard, SyncLine } from "./SyncCard";
import { LookHead, WorthALook } from "./WorthALook";
import type { LookContext } from "./WorthALook";
import { CLICK_SOUND } from "./sounds";
import styles from "./hub.module.scss";

const DASH = "–";
/** The chart's height in rem. The page then fits the panel in one piece with three hints */
const CHART_H = 76;

const COST_NAME: Readonly<Record<NetRowId, LocEntry>> = {
  tickets: HUB_LOC.moneyRowTickets, lodge: HUB_LOC.moneyRowLodgeSpend, lessons: HUB_LOC.guestsRowLessons, passes: HUB_LOC.moneyRowPassesMonth,
  lifts: HUB_LOC.tileLifts, runs: HUB_LOC.moneyRowRuns, bus: HUB_LOC.moneyRowBus, buildings: HUB_LOC.moneyRowBuildings, wages: HUB_LOC.moneyRowWages,
};

/** Opens a page, and one of its folds with it. */
function goTo(view: HubView, fold?: string): void {
  if (fold && !isFoldOpen(folds$.value, view, fold)) toggleFold(view, fold);
  view$.update(view);
}

/** One row of the month: name and reason, the value now and last month. It opens in place. The two values stand in columns of one width.
 *  The value counts from what the player saw last. now null = not known: `unknown` stands there. month -1 = a value without a month. */
function MonthRow({ id, area, month, name, why, now, unit, signed, good, unknown, last, tone, samples, tip, children }: {
  id: string; area: Entity; month: number; name: string; why: JSX.Element | string | null; now: number | null; unit: Unit; signed?: boolean; good: number; unknown?: string;
  last: ReactNode; tone?: number; samples: readonly string[]; tip?: ReactNode; children: ReactNode;
}): JSX.Element {
  const from = useSeen(`${area.index}:${area.version}|${id}`, now, month);
  const open = isFoldOpen(useValue(folds$), "overview", id);
  const touched = useValue(foldLast$) === "overview|" + id;
  return (
    <>
      <Tip tip={tip}>
        <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.scoreRow, styles.foldRow, open && styles.foldRowOpen, touched && styles.foldRowLast) }}
          selectSound={CLICK_SOUND.fold} onSelect={() => toggleFold("overview", id)}>
          <Glyph src={open ? GLYPH_FOLD_OPEN : GLYPH_FOLD_CLOSED} className={styles.foldMark} />
          <div className={styles.lookText}>
            <div className={cx(styles.lookTitle, styles.scoreTitle)}>
              <div className={styles.scoreName}>{name}</div>
              {now !== null && <SeenDelta from={from} value={now} unit={unit} good={good} />}
            </div>
            {why !== null && <div className={styles.lookDetail}>{why}</div>}
          </div>
          <StableWidth samples={samples} align="end" className={cx(styles.scoreNow, !!tone && tone > 0 && styles.scoreGood, !!tone && tone < 0 && styles.scoreBad)}>
            {now === null ? unknown ?? DASH : <SeenValue from={from} value={now} unit={unit} signed={signed} />}
          </StableWidth>
          <StableWidth samples={samples} align="end" className={styles.scoreLast}>{last}</StableWidth>
        </Button>
      </Tip>
      {open && children}
    </>
  );
}

/** The buttons at the end of an opened row. */
function Ways({ children }: { children: ReactNode }): JSX.Element {
  return <div className={styles.scoreWays}>{children}</div>;
}

function guestsWhy(l: ResortLive, loss: number): JSX.Element | null {
  if (priceTurnedShown(l) && l.priceTurnedThisMonth > 0) return <LocText entry={HUB_FMT.ovPriceLeft} args={{ N: numArg(l.priceTurnedThisMonth, Unit.Integer) }} />;
  if (loss > 0) return <LocText entry={HUB_FMT.ovGuestsLoss} args={{ PCT: numArg(loss, Unit.Percentage) }} />;
  return l.touristsThisMonth >= 0 && l.residentsThisMonth >= 0
    ? <LocText entry={HUB_FMT.ovGuestsSplit} args={{ TOURISTS: numArg(l.touristsThisMonth, Unit.Integer), RESIDENTS: numArg(l.residentsThisMonth, Unit.Integer) }} /> : null;
}

function attractionWhy(row: ResortRow, l: ResortLive | null, t: Translate): JSX.Element | string | null {
  switch (scoreWhy(row, l, todaySummer(l))) {
    case "noLodge": return t(HUB_LOC.ovWhyNoLodge);
    case "closed": return t(HUB_LOC.ovWhyClosed);
    case "efficiency": return <LocText entry={HUB_FMT.ovWhyEfficiency} args={{ PCT: numArg(l ? l.efficiencyPct : -1, Unit.Percentage), N: numArg(l ? l.attractionFull : -1, Unit.Integer) }} />;
    case "trails": return <LocText entry={HUB_FMT.ovWhyTrails} args={{ OPEN: numArg(l ? trailsBySnow(l).open : -1, Unit.Integer), TOTAL: numArg(trailsOf(row), Unit.Integer) }} />;
    case "all": return t(HUB_LOC.ovWhyAll);
    default: return null;
  }
}

/** The attraction with the way to its page. A new area has only this row. */
function AttractionRow({ row, l, last, t }: { row: ResortRow; l: ResortLive | null; last: HistoryBucket | null; t: Translate }): JSX.Element | null {
  const samples = useNumberSamples().money;
  if (l && l.attraction < 0 && !l.attractionHeld) return null;   // a city loaded paused: it comes with the first hours
  return (
    <MonthRow id="attraction" area={row.sign} month={-1} name={t(HUB_LOC.tileAttraction)} why={attractionWhy(row, l, t)}
      now={l && !l.attractionHeld && l.attraction >= 0 ? Math.round(l.attraction) : null} unit={Unit.Integer} good={1} unknown={l && l.attractionHeld ? "…" : undefined} last={last && last.attraction >= 0 ? <Num value={Math.round(last.attraction)} unit={Unit.Integer} /> : ""}
      samples={samples} tip={<TipLines lines={[t(HUB_LOC.tileTipAttraction), l && l.attractionHeld && t(HUB_LOC.tileTipHeld)]} />}>
      <InfoLine sub label={t(HUB_LOC.receiptLodgeBase)} value={numArg(l ? l.lodgePart : -1, Unit.FloatSingleFraction)} />
      <InfoLine sub label={t(HUB_LOC.receiptTerrain)} value={l && l.terrain >= 0 ? numArg(l.terrain, Unit.FloatSingleFraction, true) : DASH} />
      <InfoLine sub label={t(HUB_LOC.receiptEfficiency)} value={numArg(l ? l.efficiencyPct : -1, Unit.Percentage)} />
      <Ways><Act label={t(HUB_LOC.ovHow)} onSelect={() => goTo("attraction")} /></Ways>
    </MonthRow>
  );
}

/** The month so far beside the last one. In the off-season income and costs take the place of the guests and the net. */
function Month({ row, l, city, last, loss, t }: {
  row: ResortRow; l: ResortLive | null; city: CityStats; last: HistoryBucket | null; loss: number; t: Translate;
}): JSX.Element {
  const samples = useNumberSamples().money;
  const summer = offSeasonNow(l);
  const known = monthKnown(l);
  const cost = l && known ? largestCost(l, city) : null;
  const income = l ? netRows(l).filter((r) => r.sign > 0 && netRowShown(r.id, l, city)) : [];
  const costs = l ? netRows(l).filter((r) => r.sign < 0 && netRowShown(r.id, l, city)) : [];
  const moneyLine = (r: { id: NetRowId; value: number; sign: 1 | -1 }): JSX.Element =>
    <InfoLine key={r.id} sub label={t(COST_NAME[r.id])} value={r.value >= 0 ? <SignedNum value={r.sign * Math.round(r.value)} unit={Unit.Money} /> : DASH} />;
  const past = (v: number | undefined, unit: Unit, signed: boolean): ReactNode =>
    !last || v === undefined ? "" : signed ? <SignedNum value={Math.round(v)} unit={unit} /> : <Num value={Math.round(v)} unit={unit} />;
  const since = l && l.thisMonthSinceLoad ? t(HUB_LOC.tileTipSinceLoad) : undefined;
  const why = cost ? <LocText entry={HUB_FMT.ovLargest} args={{ NAME: t(COST_NAME[cost.id]), MONEY: numArg(Math.round(cost.value), Unit.Money) }} /> : null;
  const moneyWays = <Ways><Act label={t(HUB_LOC.ovMoneyPage)} onSelect={() => goTo("money")} /></Ways>;
  return (
    <>
      <PagePart name={monthName(city.month, t)} />
      <div className={cx(styles.infoLine, styles.infoHeader, styles.pagerKeepTail)}>
        <div className={styles.infoLabel}>{t(HUB_LOC.ovThisMonth)}</div>
        <StableWidth samples={samples} align="end" className={cx(styles.scoreNow, styles.scoreMonth)}>{monthName(city.month, t)}</StableWidth>
        <StableWidth samples={samples} align="end" className={cx(styles.scoreLast, styles.scoreMonth)}>{last ? monthName(city.month, t, 1) : ""}</StableWidth>
      </div>
      {summer ? (
        <>
          <MonthRow key="income" id="income" area={row.sign} month={city.month} name={t(HUB_LOC.historyIncome)} why={l && l.passesSoldMonth > 0 ? <LocText entry={HUB_FMT.moneyRowPassesSold} args={{ N: numArg(l.passesSoldMonth, Unit.Integer) }} /> : null}
            now={known && l ? Math.round(l.incomeMonth) : null} unit={Unit.Money} good={1} last={past(last?.income, Unit.Money, false)} samples={samples} tip={since}>
            {income.map(moneyLine)}
            {moneyWays}
          </MonthRow>
          <MonthRow key="costs" id="costs" area={row.sign} month={city.month} name={t(HUB_LOC.historyCosts)} why={why}
            now={known && l ? Math.round(l.costsMonth) : null} unit={Unit.Money} good={0} last={past(last?.costs, Unit.Money, false)} samples={samples} tip={since}>
            {costs.map(moneyLine)}
            {moneyWays}
          </MonthRow>
        </>
      ) : (
        <>
          <MonthRow key="guests" id="guests" area={row.sign} month={city.month} name={t(HUB_LOC.historyGuests)} why={l && l.guestsThisMonth > 0 ? guestsWhy(l, loss) : null}
            now={l && l.guestsThisMonth >= 0 ? l.guestsThisMonth : null} unit={Unit.Integer} good={1} last={past(last?.guests, Unit.Integer, false)} samples={samples} tip={since}>
            <InfoLine sub label={t(HUB_LOC.guestsRowTourists)} value={numArg(l ? l.touristsThisMonth : -1, Unit.Integer)} />
            <InfoLine sub label={t(HUB_LOC.guestsRowResidents)} value={numArg(l ? l.residentsThisMonth : -1, Unit.Integer)} />
            {priceTurnedShown(l) && l && <InfoLine sub label={t(HUB_LOC.guestsRowPriceTurned)} value={numArg(l.priceTurnedThisMonth, Unit.Integer)} tip={t(HUB_LOC.guestsTipPriceTurned)} />}
            {loss > 0 && <InfoLine sub label={t(HUB_LOC.opsGuestLoss)} value={numArg(loss, Unit.Percentage)} tip={t(HUB_LOC.opsGuestLossTip)} />}
            <Ways>
              <Act label={t(HUB_LOC.ovGuestPage)} onSelect={() => goTo("guests")} />
              <Act next label={t(HUB_LOC.ovPrices)} onSelect={() => goTo("money", "prices")} />
            </Ways>
          </MonthRow>
          <MonthRow key="net" id="net" area={row.sign} month={city.month} name={t(HUB_LOC.historyNet)} why={why} tone={known && l ? Math.sign(l.netMonth) : 0}
            now={known && l ? Math.round(l.netMonth) : null} unit={Unit.Money} signed good={1} last={past(last?.net, Unit.Money, true)} samples={samples} tip={since}>
            {[...income, ...costs].map(moneyLine)}
            {moneyWays}
          </MonthRow>
        </>
      )}
      <AttractionRow row={row} l={l} last={last} t={t} />
    </>
  );
}

/** The season pass while it is on sale: the price now, how many are sold, the price after the next rise. */
function PassSale({ l, city, t }: { l: ResortLive | null; city: CityStats; t: Translate }): JSX.Element | null {
  if (!l || !passesShown(l, city)) return null;
  const plan = planOf(l, false), win = plan ? planWindow(plan, l.seasonMonth, l.seasonFirstMonth) : null, sold = passFold(l);
  if (!win || (win.phase !== "opening" && win.phase !== "stepped") || !sold) return null;
  return (
    <>
      <InfoLine header label={t(HUB_LOC.ovPassSale)} value={<div className={styles.histVs}><LocText entry={HUB_FMT.ovThrough} args={{ MONTH: monthName(win.last, t) }} /></div>} />
      <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.lookRow, styles.passRow) }} onSelect={() => goTo("money", "pass")}>
        <div className={styles.passPrice}><Num value={win.price} unit={Unit.Money} /></div>
        <div className={styles.passMid}>
          {sold.max > 0 && <FlexBar className={styles.passBar} parts={[
            { grow: sold.sold, className: styles.scoreFill }, { grow: Math.max(0, sold.max - sold.sold), className: styles.barRest }]} />}
          {win.next > 0 && <div className={styles.lookDetail}><LocText entry={HUB_FMT.ovPassNext} args={{ MONEY: numArg(win.next, Unit.Money), MONTH: monthName(win.through, t) }} /></div>}
        </div>
        <div className={styles.passSold}>
          {sold.max > 0 ? <LocText entry={HUB_FMT.foldPassesOf} args={{ N: numArg(sold.sold, Unit.Integer), MAX: numArg(sold.max, Unit.Integer) }} />
            : <LocText entry={HUB_FMT.foldPasses} args={{ N: numArg(sold.sold, Unit.Integer) }} />}
        </div>
        <div className={styles.lookGo}><Glyph src="Media/Glyphs/ThickStrokeArrowRight.svg" className={styles.lookGoGlyph} /></div>
      </Button>
    </>
  );
}

/** The first skier of the city, while it is news: the lift and the way to somebody who rides it now. */
function FirstRide({ lift, t }: { lift: LiftRow; t: Translate }): JSX.Element {
  return (
    <div className={cx(styles.lookRow, styles.stepRow, styles.stepNext)}>
      <AssetIcon src={BUILD_ITEM_ICON.lift} className={styles.lookIcon} />
      <div className={styles.lookText}><div className={styles.lookTitle}><LocText entry={HUB_FMT.ovFirstRide} args={{ NAME: lift.name }} /></div></div>
      <Act label={t(HUB_LOC.followSkier)} onSelect={() => hubTriggers.followSkier(lift.entity)} />
    </div>
  );
}

/** `news`: the News page in place of the sections. It brings back the hints that are put aside, so it needs the same rows. */
export function OverviewPage({ news }: { news?: boolean }): JSX.Element {
  const t = useT();
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const live = useValue(resortLive$);
  const lifts = useValue(lifts$);
  const riders = useValue(liftRiders$);
  const problems = useValue(problems$);
  const city = useValue(city$);
  const build = useValue(build$);
  const operations = useValue(operations$);
  const mornings = useValue(avalancheMornings$), loads = useValue(snowLoads$);
  const history = useValue(history$);
  const guide = useValue(guide$);
  if (history.length > 0) setSeasonFirstMonth0(history[0].seasonFirstMonth0);
  const reports = useValue(seasonReport$);
  const syncOpen = useValue(syncCardOpen$);
  useEffect(() => () => syncCardOpen$.update(false), []);   // a view switch closes the Sync card

  const cur = currentResort(resortEntries(resorts), selected);
  const row = cur.row, sign = row && !cur.isUnlinked ? row.sign : null;
  const l = row ? liveOf(live, sign) : null;
  const areaLifts = useMemo(() => (sign ? liftsOf(lifts, sign) : []), [lifts, sign]);
  const area = useMemo(() => (sign ? history.find((h) => h && sameEntity(h.sign, sign)) ?? null : null), [history, sign]);
  const report = seasonReportOf(reports, sign);
  const season = report ? report.season : -1;
  const year = useMemo(() => (area && season >= 0 ? monthBuckets(area, seasonFirstKey(season), seasonFirstKey(season) + 11) : []), [area, season]);
  const before = useMemo(() => (season >= 0 ? compareSeason(area, season) : null), [area, season]);
  const last = useMemo(() => {
    if (!area) return null;
    const key = lastKeyOf(area) - 1;
    const b = monthBuckets(area, key, key)[0];
    return b.none ? null : b;
  }, [area]);

  if (!row) return <div className={styles.dimLine}>{DASH}</div>;
  if (news && !sign) return <NewsView look={null} />;
  if (syncOpen) return <SyncCard sign={sign} />;   // in place of the sections
  if (!sign) {
    return (
      <>
        <PagePart name={t(HUB_LOC.pageOverviewMountain)} />
        <SyncLine sign={null} />
        <UnlinkedArea />
        <LookHead hidden={null} t={t} />
      </>
    );
  }
  const counts = riders && riders.ready && sameEntity(riders.sign, sign) ? riders.lifts : null;
  const steps = stepsShown(guide, row, areaLifts, history), missing = steps && stepsMissing(row, areaLifts);   // missing: a lift, a trail or a lodge is still to build
  const done = firstSteps(row, areaLifts, build, guide.steps), rode = areaLifts.find((x) => sameEntity(x.entity, guide.lift));
  const ops = operationsAreaOf(operations, sign);
  const loss = guestLossShown(ops) ? ops.guestLossPct : 0;
  const card = cardSeason(area, report);
  const factors: readonly ProblemRow[] = factorRowsOf(problems, sign);
  const morning = morningsOf(mornings, resorts, sign), bare = !!morning.own && morning.own.choice === AVALANCHE_MORNING.NoPatrol;
  const rows = lookRows({
    band: foldBandRows(bandRowsListed(bandRowsOf(problems, sign), liftsIdleNow(areaLifts, nightLiftIds(counts), todaySummer(l))).filter((p) => !bare || p.code !== PROBLEM.HazardClosed)),   // the morning row says it, with the way out
    findings: report ? report.findings : [], lifts: areaLifts, live: l, missed: ops ? ops.missed : 0, guestLossPct: loss, danger: morning.own && !morning.own.quiet ? -1 : dangerShown(l),
    bare: bareLoads(loads, sign), firstSteps: steps, liftStep: steps && !liftDone(areaLifts), card, areas: otherAreaFaults(resorts, problems, lifts, live, row),
  });
  const settled = !!l && l.runsOpen >= 0;
  const context: LookContext = { live: l, lifts: areaLifts, factors, sign, t };
  if (news) return <NewsView look={settled ? { rows, c: context } : null} />;
  const areaKey = `${sign.index}:${sign.version}`;   // another area: its own numbers, and its own count
  const list = (!steps || rows.faults.length + rows.hints.length > 0) && settled;
  const empty = steps && row.runs <= 0 && row.liftRows <= 0;
  return (
    <>
      <SyncLine sign={sign} />
      {rode && <FirstRide lift={rode} t={t} />}
      {steps && (
        <>
          <PagePart name={t(HUB_LOC.ovToOpen)} />
          <InfoLine header label={t(HUB_LOC.ovToOpen)} value={<div className={styles.histVs}>
            <LocText entry={HUB_FMT.ovStepsDone} args={{ N: numArg(done.filter((s) => s.done).length, Unit.Integer), TOTAL: numArg(done.length, Unit.Integer) }} /></div>} />
          <FirstSteps row={row} lifts={areaLifts} build={build} skier={guide.steps} problem={stepProblem(problems, sign, areaLifts)}
            wait={skierWait(l, city.month, snowmakingMisses(operations, sign))} guns={ops ? ops.gunsCost : -1} t={t} />
        </>
      )}
      {!steps && <ResortStars sign={sign} t={t} />}
      {!steps && <SeasonGoals sign={sign} t={t} />}
      {list && <WorthALook rows={rows} morning={{ own: morning.own, away: morning.away, hut: findBuildItem(build, "patrolHut")?.locked === false, loads: loadsOf(loads, resorts, sign) }} c={context} />}
      {!missing && <PassSale l={l} city={city} t={t} />}
      {empty ? <AttractionRow key={areaKey} row={row} l={l} last={null} t={t} /> : <Month key={areaKey} row={row} l={l} city={city} last={last} loss={loss} t={t} />}
      {steps && !list && <LookHead hidden={null} t={t} />}
      {!steps && year.some((x) => !x.none) && (
        <>
          <PagePart name={t(HUB_LOC.pageSeasonYear)} />
          <SeasonLink sign={sign} t={t} header />
          <SeasonNet now={year} before={before} season={season} live={l} height={CHART_H} t={t} onOpen={() => { seasonPick$.update(-1); view$.update("season"); }} />
        </>
      )}
    </>
  );
}
