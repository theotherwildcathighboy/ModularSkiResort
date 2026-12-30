/*
 * The Money ("Finances") view: what the resort earns and costs this month, and the one net.
 * On top what the player sets: PRICES (fold, open by default: the ticket, the lesson) and SEASON PASS (fold: the pass plan). Then
 * three rows like the game's budget panel: INCOME (fold) / RUNNING COSTS (fold) / Net. Every number is C#'s (HubRules.IncomeMonth / CostsMonth / NetMonth, contract
 * 38). The UI sums nothing. Those two folds hold ONLY the Net's nine rows (four incomes, five running costs). The rows sum to their header.
 * An income row is hidden only while it holds no money (hubRules.netRowShown).
 * Costs arrive positive and the view shows them negated. A negative (unknown) cost shows "–", never "+". MONEY_PRICE_LINE shows the
 * ticket price and the ski-day share (priceFactorPct mirrors C# SkiDayRules.PriceFactor). RUNNING COSTS and ALSO are Folds.
 * Panel file (rule R11): subscribes resorts$, selectedResort$, resortLive$, city$, build$, runs$.
 */
import { useCallback, useState } from "react";
import type { ReactNode } from "react";
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import type { Entity } from "cs2/utils";
import { RUN_KIND, build$, city$, convert$, hubTriggers, problems$, resortLive$, resorts$, runs$, entityId, sameEntity, selectedResort$ } from "../bindings";
import type { BuildItem, BuildItemId, CityStats, ProblemRow, ResortLive, ResortRow, RunRow } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import { BUILD_ITEMS, LUXURY_PRICE_TOLERANCE, findBuildItem } from "./buildItems";
import {
  DEMAND_EXAMPLE_BELOW, PASS_AUTO_MAX, PASS_AUTO_TICKETS, PASS_FULL_AT, autoTicket, defaultEarly, destFee, destFeeMax, destSharePct, PASS_PRICE_STOPS, PASS_SPAN, PRICE_STOPS, RISE_STOPS, TICKET_AUTO_MIN, areaTicketOf, calendarMonthOf,
  clampPassPrice, clampRisePct, cycleMonth, defaultPlan, demandHeat, demandWord, fewerPct, firstBit, hubPrice, lastBit, liveOf, monthChip,
  netRowShown, passFullPrice, passPriceNow, passFold, passesShown, planMonthsArg, planOf, planWindow, presaleShown, priceInMonth, priceLineMode, sightseeingFare, dayWorth, DAY_WORTH_MAX,
  judgedShare, passTicketOf, seasonPassTicketOf, passesNoLift, passesSoldOut, sanitizePlan, schoolBuiltOf, schoolClosedKey, schoolState, closedWhy, convertWaiting, seasonMonthOf, ticketsRow,
  winterMonthMask, guestPriceFactor, guestPriceFull, guestPartyPriceFull, guestPassDemand, guestPassTicket, guestWorth, budgetRange, factorPct, passNotGoodAt,
} from "./hubRules";
import type { Budgets, ClosedWhy, PassPlan, PlanWindow, SchoolState } from "./hubRules";
import { HUB_FMT, HUB_LOC, LIFT_TYPE, demandWordEntry, monthName, monthShortName } from "./hubText";
import { Divider, InfoLine, LocText, Num, PagePart, SignedNum, StableWidth, SubLine, Tip, TipLines, areaArg, cx, numArg, useNumberSamples, useUnits } from "./parts";
import type { NumberSamples } from "./parts";
import { currentResort, resortEntries, runsOf } from "./resortData";
import { Fold } from "./fit";
import { LessonPrice } from "./LessonPrice";
import { SeasonLink } from "./SeasonLink";
import { Slider } from "./Slider";
import styles from "./hub.module.scss";

const DASH = "–";

/** A rate of a build item for a tooltip argument ("–" when absent or unknown). */
function rate(build: readonly BuildItem[], id: BuildItemId, field: "monthlyPerHa" | "monthly" | "monthlyPerKm"): JSX.Element | string {
  const item = findBuildItem(build, id);
  const v = item ? item[field] : undefined;
  return typeof v === "number" ? numArg(v, Unit.Money) : DASH;
}

/** A rate that bills now (a row shows even when no run lists the feature, e.g. a run that just changed). */
function billed(v: number | undefined): boolean {
  return typeof v === "number" && v > 0;
}

/** A money value cell (StableWidth of the shared samples). */
function Cell({ samples, children }: { samples: NumberSamples; children: JSX.Element | string }): JSX.Element {
  return <StableWidth samples={samples.money} align="end">{children}</StableWidth>;
}

/** A cost, shown negated. Unknown (negative) -> "–". */
function costValue(v: number): JSX.Element | string {
  return Number.isFinite(v) && v >= 0 ? <SignedNum value={-v} unit={Unit.Money} /> : DASH;
}

/** An income row's value as sent. Unknown (negative) -> "–". */
function incomeValue(v: number): JSX.Element | string {
  return Number.isFinite(v) && v >= 0 ? <SignedNum value={v} unit={Unit.Money} /> : DASH;
}

/** The features this area's runs have: natural, groomed, guns on, lights on, cat track with guns on.
 *  The Runs tooltip lists only their rows. */
interface RunFeatureSet { natural: boolean; groomed: boolean; guns: boolean; lights: boolean; tracks: boolean }

function featuresOf(runs: readonly RunRow[]): RunFeatureSet {
  const f: RunFeatureSet = { natural: false, groomed: false, guns: false, lights: false, tracks: false };
  for (const r of runs) {
    if (!r) continue;
    if (r.kind === RUN_KIND.Natural) f.natural = true;
    else if (r.kind === RUN_KIND.CatTrack) f.tracks ||= r.gunSpacingM > 0;
    else {
      f.groomed = true;
      f.guns ||= r.gunSpacingM > 0;
      f.lights ||= r.lightSpacingM > 0;
    }
  }
  return f;
}

/** The FINANCES header with its Info glyph: the column is "<name> so far" (no "partial" mark). A month counted since
 *  the load says so in the header's tooltip (TILE_TIP_SINCE_LOAD, as the Finances tile does). */
function MoneyHeader({ l, month, samples, t }: { l: ResortLive | null; month: string; samples: NumberSamples; t: Translate }): JSX.Element {
  return (
    <InfoLine
      header
      info
      label={t(HUB_LOC.sectionMoney)}
      value={<Cell samples={samples}>
        <LocText entry={HUB_FMT.moneyColMonth} args={{ MONTH: month }} />
      </Cell>}
      tip={<TipLines lines={[t(HUB_LOC.moneyNotePanel), l && l.thisMonthSinceLoad && t(HUB_LOC.tileTipSinceLoad), l && l.netEstimated && t(HUB_LOC.moneyNoteEst)]} />}
    />
  );
}

/** The line items C# sent (every lift type that has a line tile), table order. */
function sentLines(build: readonly BuildItem[]): Array<{ id: BuildItemId; liftType: string }> {
  const out: Array<{ id: BuildItemId; liftType: string }> = [];
  for (const m of BUILD_ITEMS) if (m.kind === "line" && findBuildItem(build, m.id)) out.push({ id: m.id, liftType: m.liftType });
  return out;
}

/** The lifts row: the lift charge booked this month. Its tooltip has today's rate and the per-type rates. */
function LiftsRow({ row, l, build, samples, t }: {
  row: ResortRow; l: ResortLive | null; build: readonly BuildItem[]; samples: NumberSamples; t: Translate;
}): JSX.Element {
  const billed = l ? l.liftsBilled : -1;
  const reduced = l ? l.liftsBilledReduced : -1;
  const FULL = billed >= 0 && reduced >= 0 ? numArg(billed - reduced, Unit.Integer) : DASH;
  const REDUCED = numArg(reduced, Unit.Integer);
  const lines = sentLines(build);
  const booked = <LocText key="r" entry={HUB_FMT.moneyTipLiftsRate} args={{ RATE: numArg(l ? l.liftCostMonth : -1, Unit.Money) }} />;
  // One type -> today's text with its rates. Two or more -> the per-type lines.
  const tip = lines.length >= 2
    ? <TipLines lines={[
      booked,
      <LocText key="l" entry={HUB_FMT.moneyTipLiftsTypes} args={{ FULL, REDUCED }} />,
      ...lines.map((x) => (
        <LocText key={x.id} entry={HUB_FMT.moneyTipLiftRate} args={{
          TYPE: LIFT_TYPE[x.liftType] ? t(LIFT_TYPE[x.liftType]) : x.liftType,
          BASE: rate(build, x.id, "monthly"), PERKM: rate(build, x.id, "monthlyPerKm"),
        }} />
      )),
    ]} />
    : <TipLines lines={[
      booked,
      <LocText key="l" entry={HUB_FMT.moneyTipLifts} args={{
        BASE: rate(build, lines.length === 1 ? lines[0].id : "lift", "monthly"),
        PERKM: rate(build, lines.length === 1 ? lines[0].id : "lift", "monthlyPerKm"),
        FULL, REDUCED,
      }} />,
    ]} />;
  return (
    <InfoLine
      sub
      label={<LocText entry={HUB_FMT.moneyRowLifts} args={{ N: numArg(billed, Unit.Integer), LEN: numArg(row.liftLengthM, Unit.Length) }} />}
      value={<Cell samples={samples}>{costValue(l ? l.liftChargedMonth : -1)}</Cell>}
      tip={tip}
    />
  );
}

/** The coach bill booked this month, and the depots' fact row under it (netRowShown: only while the row holds money). */
function BusRow({ l, city, samples, t }: { l: ResortLive | null; city: CityStats; samples: NumberSamples; t: Translate }): JSX.Element | null {
  if (!l || !netRowShown("bus", l, city)) return null;
  return (
    <>
      <InfoLine
        sub
        label={t(HUB_LOC.moneyRowBus)}
        value={<Cell samples={samples}>{costValue(l.busChargedMonth)}</Cell>}
        tip={t(HUB_LOC.moneyTipBusBooked)}
      />
      <SubLine>
        <LocText entry={HUB_FMT.moneyFactBus} args={{
          N: numArg(l.depots, Unit.Integer),
          GUESTS: l.busGuestsMonth >= 0 ? numArg(l.busGuestsMonth, Unit.Integer) : DASH,
          RATE: numArg(l.busBillMonth, Unit.MoneyPerMonth),
        }} />
      </SubLine>
    </>
  );
}

/** Run upkeep booked this month. The tooltip lists today's rate per month for each feature the area's runs have (or that bills now). */
function RunsRow({ l, feats, samples, t }: { l: ResortLive | null; feats: RunFeatureSet; samples: NumberSamples; t: Translate }): JSX.Element {
  const imperial = useUnits().lengthImperial;   // Options > Lengths and elevation
  const ha = (v: number | undefined): JSX.Element | string => areaArg(v, imperial);   // ha or acres
  return (
    <InfoLine
      sub
      label={t(HUB_LOC.moneyRowRuns)}
      value={<Cell samples={samples}>{costValue(l ? l.runCostMonth : -1)}</Cell>}
      tip={<TipLines lines={[
        t(HUB_LOC.moneyTipRunsBooked),
        feats.natural && { label: <LocText entry={HUB_FMT.moneyRowNatural} args={{ HA: ha(l?.haNatural) }} />, value: <Num value={0} unit={Unit.Money} /> },
        (feats.groomed || billed(l?.costGroomingMonth)) && { label: <LocText entry={HUB_FMT.moneyRowGrooming} args={{ HA: ha(l?.haGroomed) }} />, value: costValue(l ? l.costGroomingMonth : -1) },
        (feats.guns || billed(l?.costSnowmakingMonth)) && { label: <LocText entry={HUB_FMT.moneyRowSnowmaking} args={{ HA: ha(l?.haSnowmaking) }} />, value: costValue(l ? l.costSnowmakingMonth : -1) },
        (feats.lights || billed(l?.costLightsMonth)) && { label: <LocText entry={HUB_FMT.moneyRowLights} args={{ HA: ha(l?.haLit) }} />, value: costValue(l ? l.costLightsMonth : -1) },
        (feats.tracks || billed(l?.costCatTracksMonth)) && { label: <LocText entry={HUB_FMT.moneyRowCatTracks} args={{ HA: ha(l?.haCatTracks) }} />, value: costValue(l ? l.costCatTracksMonth : -1) },
      ]} />}
    />
  );
}

/** Buildings / wages so far = today's rate × the share of the month simulated (C#'s rows, nothing multiplied here). */
function SoFarRow({ label, value, rateNow, l, samples, t, extra }: {
  label: string; value: number; rateNow: number; l: ResortLive | null; samples: NumberSamples; t: Translate; extra?: string;
}): JSX.Element {
  return (
    <InfoLine
      sub
      label={label}
      mark={value < 0 ? "≈" : null}
      value={<Cell samples={samples}>{costValue(value)}</Cell>}
      tip={<TipLines lines={[
        <LocText key="s" entry={HUB_FMT.moneyTipSoFar} args={{
          RATE: numArg(rateNow, Unit.Money), SHARE: l && l.monthShare >= 0 ? numArg(Math.round(l.monthShare * 100), Unit.Percentage) : DASH,
        }} />,
        <LocText key="b" entry={HUB_FMT.moneyTipBuildings} args={{
          UPKEEP: numArg(l ? l.buildingsMonth : -1, Unit.Money), WAGES: numArg(l ? l.wagesMonth : -1, Unit.Money),
          FILLED: numArg(l ? l.jobsFilled : -1, Unit.Integer), JOBS: numArg(l ? l.jobs : -1, Unit.Integer),
        }} />,
        extra,
      ]} />}
    />
  );
}

/** Lodge spend booked this month (netRowShown: the setting is on or it holds money). */
function LodgeSpendRow({ l, city, samples, t }: { l: ResortLive | null; city: CityStats; samples: NumberSamples; t: Translate }): JSX.Element | null {
  if (!l || !netRowShown("lodge", l, city)) return null;
  return (
    <InfoLine
      sub
      label={t(HUB_LOC.moneyRowLodgeSpend)}
      value={<Cell samples={samples}>{incomeValue(l.lodgeIncomeMonth)}</Cell>}
      tip={t(HUB_LOC.moneyTipLodgeSpend)}
    />
  );
}

/** Season passes sold this month (pre-season sales land in their sale month). The tooltip shows the pre-season part. */
function PassesMonthRow({ l, city, samples, t }: { l: ResortLive | null; city: CityStats; samples: NumberSamples; t: Translate }): JSX.Element | null {
  if (!l || !netRowShown("passes", l, city)) return null;
  return (
    <InfoLine
      sub
      label={l.passesSoldMonth > 0 ? <LocText entry={HUB_FMT.moneyRowPassesSold} args={{ N: numArg(l.passesSoldMonth, Unit.Integer) }} /> : t(HUB_LOC.moneyRowPassesMonth)}
      value={<Cell samples={samples}>{incomeValue(l.passIncomeMonth)}</Cell>}
      tip={<TipLines lines={[
        <LocText key="p" entry={HUB_FMT.moneyTipPassesMonth} args={{}} />]} />}
    />
  );
}

/** The Season pass fold's last rows: the passes sold this season with what they paid, the part of them
 *  sold before the season, and the pass holders who came this month. */
function PassRows({ l, month, samples, t }: { l: ResortLive | null; month: string; samples: NumberSamples; t: Translate }): JSX.Element {
  const sold = l ? l.passesSoldSeason : -1, held = l ? l.passesInForce : -1;
  const paid = l && !(sold === 0 && held > 0) ? l.passIncomeSeason : -1;   // valid passes without a counted sale (a city whose month was not saved): what they paid is not known, not 0
  const holders = l ? l.passHoldersThisMonth : -1;
  return (
    <>
      <InfoLine
        label={<LocText entry={HUB_FMT.moneyRowPasses} args={{ N: numArg(paid >= 0 ? sold : held, Unit.Integer) }} />}
        value={<Cell samples={samples}>{incomeValue(paid)}</Cell>}
        tip={<TipLines lines={[
          t(HUB_LOC.moneyTipPasses),
          sold > 0 && l && l.passIncomeSeason >= 0 && <LocText key="a" entry={HUB_FMT.moneyTipPassesAvg} args={{ PRICE: numArg(Math.round(l.passIncomeSeason / sold), Unit.Money) }} />,
        ]} />}
      />
      {presaleShown(l) && l && (
        <InfoLine
          sub
          label={<LocText entry={HUB_FMT.moneyRowPassesPre} args={{ N: numArg(l.passesPreSeason, Unit.Integer) }} />}
          value={<Cell samples={samples}>{incomeValue(l.passIncomePreSeason)}</Cell>}
          tip={t(HUB_LOC.moneyTipPassesPre)}
        />
      )}
      <InfoLine
        sub
        label={<LocText entry={HUB_FMT.moneyRowPassHolders} args={{ MONTH: month }} />}
        value={<Cell samples={samples}>{holders >= 0 ? <Num value={holders} unit={Unit.Integer} /> : DASH}</Cell>}
        tip={t(HUB_LOC.moneyTipPassHolders)}
      />
    </>
  );
}

/** The lessons booked this month, drawn once a lesson was taken, or as a 0 with its cause: no ski school, no counted green run, the school
 *  switched off. No row while no run counts at all (summer): nothing to explain then. */
function LessonRow({ l, city, school, why, samples, t }: {
  l: ResortLive | null; city: CityStats; school: SchoolState; why: ClosedWhy; samples: NumberSamples; t: Translate;
}): JSX.Element | null {
  // Lessons need an installed, switched-on school and a counted green run or cat track: "none", "noGreen", "noOpenGreen" and "off" are
  // the 0s with a cause.
  const noRun = school === "noGreen" || school === "noOpenGreen";
  if (!l || (!netRowShown("lessons", l, city) && school !== "none" && !noRun && school !== "off" && school !== "closed")) return null;
  return (
    <InfoLine
      sub
      flag={school === "none" ? t(HUB_LOC.noSchool) : school === "noGreen" ? t(HUB_LOC.schoolNoGreen)
        : school === "noOpenGreen" ? t(HUB_LOC.schoolNoOpenGreen) : school === "off" ? t(HUB_LOC.schoolOff)
        : school === "closed" ? t(HUB_LOC[schoolClosedKey(why)]) : undefined}
      label={<LocText entry={HUB_FMT.moneyRowLessons} args={{ N: numArg(Math.max(0, l.lessonsThisMonth), Unit.Integer) }} />}
      value={<Cell samples={samples}>{incomeValue(l.lessonIncomeMonth)}</Cell>}
      tip={t(HUB_LOC.moneyTipLessons)}
    />
  );
}

function NetRow({ l, samples, t }: { l: ResortLive | null; samples: NumberSamples; t: Translate }): JSX.Element {
  return (
    <InfoLine
      label={t(HUB_LOC.moneyNet)}
      mark={l && l.netEstimated ? "≈" : null}
      value={<Cell samples={samples}>{l ? <SignedNum value={l.netMonth} unit={Unit.Money} /> : DASH}</Cell>}
      tip={t(HUB_LOC.moneyTipNet)}
    />
  );
}

/** The lift tickets booked this month (ticketsThisMonth, the Net's first row). "off" keeps its label. */
function TicketsRow({ l, price, samples, month, t }: { l: ResortLive | null; price: number; samples: NumberSamples; month: number; t: Translate }): JSX.Element {
  const kind = l ? ticketsRow(l, price) : "unknown", off = kind === "off";
  return (
    <InfoLine
      sub
      label={off ? t(HUB_LOC.moneyTicketsOff) : t(HUB_LOC.moneyRowTickets)}
      value={<Cell samples={samples}>{incomeValue(l ? l.ticketsThisMonth : -1)}</Cell>}
      tip={<TipLines lines={[
        t(HUB_LOC.moneyTicketsTip),
        t(HUB_LOC.guestsTipTickets),   // where the money goes (was the Guests view's Ticket money row)
        <LocText key="p" entry={HUB_FMT.moneyTicketsPrice} args={{ PRICE: numArg(price, Unit.Money) }} />,
        l && kind === "last" && {
          label: <LocText entry={HUB_FMT.moneyTicketsLast} args={{ MONTH: monthName(month, t, 1), N: numArg(l.ticketPaidMonth, Unit.Integer) }} />,
          value: incomeValue(l.ticketIncomeMonth),
        },
      ]} />}
    />
  );
}

/** The demand of a factor percent in plain words (the guests a ticket turns away, the buyers a pass puts off), or "–" (unknown). */
function demandText(pct: number, who: "guests" | "buyers", t: Translate): string {
  const w = demandWord(pct);
  return w ? t(demandWordEntry(w, who)) : DASH;
}

/** Under the tickets row: the area's ticket price and its demand in one word (hubRules.demandWord of guestPriceFactor)
 *  with the price slider under it. The slider writes the area's own price on release (trigger setAreaTicket; "Use default"
 *  goes back to the Options price). While dragging, the line shows the price under the pointer and its word, live, with no trigger. The
 *  track is green up to this area's full-demand price (hubRules.guestPriceFull), then amber to red (hubRules.demandHeat).
 *  Tooltip: the fact line with this area's limit, "about N % fewer than at the limit" at the shown price (hubRules.fewerPct,
 *  above the limit and under DEMAND_EXAMPLE_BELOW), the lever lines (attraction, lodges, or that both are done), and the pass holders.
 *  All of it is the average of the area's own guests, each with a budget (`budgets`, hubRules.guestPriceFactor).
 *  `price` = hubRules.areaTicketOf (the area's own price, else the Options price): -1 ("–", no thumb) until C# sends the city. The label is one text node (check-bundle rule R13). */
function PriceLine({ sign, own, auto, waits, nextSeason, price, tolerance, worth, budgets, passPrice, passShare, mode, t }: {
  sign: Entity; own: boolean; auto: boolean; waits: boolean; nextSeason: number; price: number; tolerance: number; worth: number; budgets: Budgets; passPrice: number; passShare: number; mode: "ski" | "tram" | "off" | "snow"; t: Translate;
}): JSX.Element {
  // The slider's shown value, tied to the price it was shown against: after a load the price is another one, and a value kept from
  // before must not be read for a frame. The slider reports its value in an effect, one render late.
  const [sh, setSh] = useState({ v: price, base: price });
  const onShown = useCallback((v: number) => setSh((p) => (p.v === v && p.base === price ? p : { v, base: price })), [price]);
  // The ski days' price tolerance of the area (ResortLive.priceTolerance). -1 = unknown (before its first ski-day pass after a load): the
  // demand word then shows "–", not the word of tolerance 0. The same while the worth of a day is unknown (`worth` 0 or less, the first
  // moments after a load): the track stays green then, so a high price of a good resort never flashes red.
  const known = tolerance >= 0 && worth > 0;
  const tol = tolerance > 0 ? tolerance : 0;
  const now = price >= 0 ? (sh.base === price ? sh.v : price) : -1;
  const factor = guestPriceFactor(budgets, now, tol, worth);
  const pct = factorPct(factor);
  const full = guestPriceFull(budgets, tol, worth);
  const tip = <TipLines lines={[
    // At a worth of 1 every budget decides alike.
    known && worth > 1 && <LocText key="a" entry={HUB_FMT.moneyPriceTipAbove} args={{ FULL: numArg(full, Unit.Money) }} />,
    known && worth <= 1 && <LocText key="a" entry={HUB_FMT.moneyPriceTipAboveAll} args={{ FULL: numArg(full, Unit.Money) }} />,
    // game-sent tourist groups check the price on their own, gentler curve.
    known && <LocText key="o" entry={HUB_FMT.moneyPriceTipOutings} args={{ FULL: numArg(guestPartyPriceFull(budgets, tol, worth), Unit.Money) }} />,
    known && now > full && pct >= 0 && pct < DEMAND_EXAMPLE_BELOW && <LocText key="e" entry={HUB_FMT.moneyPriceTipExample} args={{
      PRICE: numArg(now, Unit.Money), PCT: numArg(fewerPct(factor), Unit.Percentage), FULL: numArg(full, Unit.Money),
    }} />,
    // The lever lines, each only while it still raises something: the attraction up to its maximum, the lodges up to the luxury tier (Summit, Grand
    // or a merged building of that tier). Both done: say so.
    known && worth < DAY_WORTH_MAX && t(HUB_LOC.moneyPriceTipAttraction),
    known && tol < LUXURY_PRICE_TOLERANCE && t(HUB_LOC.moneyPriceTipLodges),
    known && worth >= DAY_WORTH_MAX && tol >= LUXURY_PRICE_TOLERANCE && t(HUB_LOC.moneyPriceTipMax),
    t(HUB_LOC.moneyPriceTipPasses),
    // with passes on and the destination fee (pass / 4) below its most at the shown ticket, the lever that lifts it.
    passShare > 0 && now > 0 && destFee(passPrice, now) < destFeeMax(now) && t(HUB_LOC.moneyDestTipRaise),
    // whose price it is
    own ? t(HUB_LOC.moneyPriceTipOwn) : waits ? <LocText key="w" entry={HUB_FMT.moneyPriceTipWaits} args={{ MONTH: monthName(nextSeason, t) }} /> : auto ? <LocText key="w" entry={HUB_FMT.moneyPriceTipAuto} args={{ MIN: numArg(TICKET_AUTO_MIN, Unit.Money) }} /> : t(HUB_LOC.moneyPriceTipDefault),
  ]} />;
  const name = t(auto && !waits && !own && now === price ? HUB_LOC.moneyTicketNameAuto : HUB_LOC.moneyTicketName);   // under the pointer it is a price of the player's
  const heat = (v: number): readonly [number, number] => demandHeat(known ? factorPct(guestPriceFactor(budgets, v, tol, worth)) : 100);
  return (
    <div className={styles.priceBlock}>
      <div className={styles.priceHead}>
      <Tip tip={tip}>
        <div className={cx(styles.priceRowText, styles.priceHeadText)}>
          {/* with no trail open: a tram's sightseeing fare, the wait for snow, or the off-season (no demand word) */}
          {pct < 0 ? DASH : now === 0 ? t(HUB_LOC.moneyPriceLineOff)
            : mode === "tram" ? <LocText entry={HUB_FMT.moneyPriceLineTram} args={{ NAME: name, PRICE: numArg(now, Unit.Money), FARE: numArg(sightseeingFare(now), Unit.Money) }} />
            : mode === "snow" ? <LocText entry={HUB_FMT.moneyPriceLineSnow} args={{ NAME: name, PRICE: numArg(now, Unit.Money) }} />
            : mode === "off" ? <LocText entry={HUB_FMT.moneyPriceLineOffSeason} args={{ NAME: name, PRICE: numArg(now, Unit.Money) }} />
            : <LocText entry={HUB_FMT.moneyPriceLine} args={{ NAME: name, PRICE: numArg(now, Unit.Money), WORD: known ? demandText(pct, "guests", t) : DASH }} />}
        </div>
      </Tip>
      <UseDefault label={t(auto ? HUB_LOC.moneyUseAutoTicket : HUB_LOC.moneyUseDefaultTicket)} live={own} onSelect={() => hubTriggers.setAreaUseDefault(sign, 1)} />
      </div>
      <Slider wide stops={PRICE_STOPS} value={price} heat={heat} format={(v) => numArg(v, Unit.Money)} samples={[]}
        onShown={onShown} onCommit={(v) => hubTriggers.setAreaTicket(sign, v)} />
    </div>
  );
}

/** the small button back to the Options default, at the right end of the label line above the slider: the game's reset glyph (its key-binding
 *  reset), the words in the tooltip (the words beside a long label do not fit at a larger text scale). Always in the row, hidden while the area
 *  uses the default, so nothing moves with the first edit. */
function UseDefault({ label, live, onSelect }: { label: string; live: boolean; onSelect: () => void }): JSX.Element {
  return (
    <Tip tip={label} off={!live}>
      <Button focusKey={FOCUS_DISABLED} variant="icon" src="Media/Glyphs/ArrowCircular.svg" tinted className={cx(styles.priceDefault, !live && styles.hiddenKeepSpace)}
        disabled={!live} onSelect={() => { if (live) onSelect(); }} />
    </Tip>
  );
}

/** the next plan's 12 season months in two rows of six, in season order (the first row starts with the season's first month).
 *  A chip shows off / on sale / a rise (hubRules.monthChip); winter months are underlined, the month now is outlined. A click sends the
 *  cycled masks (hubRules.cycleMonth); C# sanitizes them again. a legend row under it names the four marks; `off` (lift tickets
 *  off: no pass sale) dims the chips and takes no click. */
function MonthStrip({ plan, seasonMonth, firstMonth, winterMask, off, onPick, t }: {
  plan: PassPlan; seasonMonth: number; firstMonth: number; winterMask: number; off: boolean; onPick: (p: PassPlan) => void; t: Translate;
}): JSX.Element {
  const tip = <TipLines lines={[t(HUB_LOC.moneyMonthsTip), t(HUB_LOC.moneyMonthsTipRun)]} />;
  const row = (from: number): JSX.Element => (
    <div className={styles.monthRow}>
      {Array.from({ length: 6 }, (_, k) => {
        const m = from + k;
        const chip = monthChip(plan, m);
        return (
          <Button key={m} focusKey={FOCUS_DISABLED} selected={chip !== "off"} disabled={off}
            theme={{ button: cx(styles.monthChip, chip === "sale" && styles.monthSale, chip === "rise" && styles.monthRise,
              (winterMask & (1 << m)) !== 0 && styles.monthWinter, m === seasonMonth && styles.monthNow) }}
            onSelect={() => { if (!off) onPick(cycleMonth(plan, m)); }}>
            {monthShortName(calendarMonthOf(m, firstMonth), t)}
          </Button>
        );
      })}
    </div>
  );
  const key = (mark: string, label: string): JSX.Element => (
    <div className={styles.legendItem}>
      <div className={cx(styles.legendSwatch, mark)} />
      <div className={styles.legendLabel}>{label}</div>
    </div>
  );
  return (
    <Tip tip={tip}>
      <div className={styles.monthStrip}>
        {row(0)}{row(6)}
        <div className={styles.monthLegend}>
          {key(styles.legendSale, t(HUB_LOC.moneyLegendSale))}
          {key(styles.legendRise, t(HUB_LOC.moneyLegendRise))}
          {key(styles.legendWinter, t(HUB_LOC.moneyLegendWinter))}
          {key(styles.legendNow, t(HUB_LOC.moneyLegendNow))}
        </div>
      </div>
    </Tip>
  );
}

/** The season pass block of an area (the area's own plan or the Options default plan).
 *  the first slider sets the EARLY price of the NEXT plan (the plan the area's controls edit: this season's while its sale has
 *  not started, else the next season's). Under it: the rise per step (0-50 %) and the 12-month strip (on sale / rise months). The sale
 *  line says the price paid now in THIS season's plan and how long it holds, with the demand word of that price (hubRules.planDemand =
 *  C# SkiPassPlanRules.Demand: value left counted in the winter, or in the player's own season). Once a pass is sold or the sale is over the plan is locked: while
 *  its sale runs the heading has the price in force, and a "Next season" line names the slider. Drawn while passes are on (an Options setting). Without a live row (C# not sent yet) the Options price and
 *  the default plan stand in.
 *  Every row is drawn in every state, so
 *  no row comes or goes under the pointer and the view never re-pages from an edit. The one exception is the sold-out line, which comes with
 *  an hourly sale, not with an edit. With lift tickets off (ticket 0) there is no pass
 *  sale (C# SkiPassPlanRules.SalePrice): the controls stay in place, dimmed and dead, and the sale line says why. The destination
 *  line always holds its place; the "Use the default" button is hidden while the area is on the default plan. */
function PassLine({ sign, city, l, t }: { sign: Entity; city: CityStats; l: ResortLive | null; t: Translate }): JSX.Element | null {
  const live = useValue(resortLive$), rows = useValue(resorts$);
  const sent = planOf(l, true);
  const paid = areaTicketOf(l, city);
  const ticket = seasonPassTicketOf(l, paid);   // what the pass is judged against, by a household with a budget of 1
  const def = defaultPlan(defaultEarly(city.passPrice, ticket));   // stands in without a live row
  const base = (sent ?? def).early;
  // The slider's shown value, tied to the price it was shown against (see PriceLine: nothing stale for a frame after a load)
  const [sh, setSh] = useState({ v: base, base });
  const onShown = useCallback((v: number) => setSh((p) => (p.v === v && p.base === base ? p : { v, base })), [base]);
  // The rise slider's shown value, so its line follows the drag ("No price rise" at 0)
  const riseNow = clampRisePct((sent ?? def).risePct);
  const [rise, setRise] = useState({ v: riseNow, base: riseNow });
  const onRise = useCallback((v: number) => setRise((p) => (p.v === v && p.base === riseNow ? p : { v, base: riseNow })), [riseNow]);
  const counted = passTicketOf(l, paid);
  const worth = dayWorth(l);
  if (!(city.passShare > 0)) return null;
  const ticketsOff = !(paid > 0);
  const dragging = sh.base === base && sh.v !== base && PASS_PRICE_STOPS.indexOf(sh.v) >= 0;
  const early = dragging ? sh.v : base;
  const next: PassPlan = { ...(sent ?? def), early };
  const automatic = !dragging && !ticketsOff && !(city.passPrice > 0) && !(l && l.planOwnEarly);
  const whole = autoTicket(ticket) === paid;   // the automatic price counts the area's whole ticket
  const locked = !!l && l.planLocked;
  const inForce = locked ? planOf(l, false) ?? next : next;
  const seasonMonth = l && l.seasonMonth >= 0 ? l.seasonMonth : seasonMonthOf(city.month, city.seasonFirstMonth);
  const firstMonth = l && l.seasonFirstMonth >= 1 ? l.seasonFirstMonth : city.seasonFirstMonth;
  const win = planWindow(inForce, seasonMonth, firstMonth);
  const now = passPriceNow(l, win, dragging);
  const open = now > 0;
  const shut = passNotGoodAt(l, open ? now : inForce.early, live);
  const valueLeft = l && l.valueLeftPct >= 0 ? l.valueLeftPct / 100 : 1;
  // the price judged: the price paid now while on sale, else the opening price of the next sale (this season's before its run, the
  // next plan's after it)
  const judged = open ? now : win && win.phase === "closed" ? clampPassPrice(next.early) : clampPassPrice(inForce.early);
  const pct = open && !dragging && l && l.passDemandPct >= 0 ? l.passDemandPct
    : factorPct(guestPassDemand(l?.budgets, judged, ticket, open ? valueLeft : 1, worth));
  const [least, most] = budgetRange(l?.budgets, false);
  const full = passFullPrice(guestPassTicket(ticket, worth, least));
  const word = ticketsOff ? DASH : demandText(pct, "buyers", t);
  const tip = <TipLines lines={[
    automatic && whole && <LocText key="w" entry={HUB_FMT.moneyPassTipAutoWhole} args={{ N: numArg(PASS_AUTO_TICKETS, Unit.Integer), TICKET: numArg(paid, Unit.Money) }} />,
    automatic && !whole && <LocText key="p" entry={HUB_FMT.moneyPassTipAutoPart} args={{ N: numArg(PASS_AUTO_TICKETS, Unit.Integer), MAX: numArg(PASS_AUTO_MAX, Unit.Money) }} />,
    automatic && t(HUB_LOC.moneyPassTipAuto),
    <LocText key="a" entry={HUB_FMT.moneyPassTipAbove} args={{ FULL: numArg(full, Unit.Money) }} />,
    judged > full && pct >= 0 && pct < DEMAND_EXAMPLE_BELOW && <LocText key="e" entry={HUB_FMT.moneyPassTipExample} args={{
      PRICE: numArg(judged, Unit.Money), PCT: numArg(fewerPct(guestPassDemand(l?.budgets, judged, ticket, 1, worth)), Unit.Percentage), FULL: numArg(full, Unit.Money),
    }} />,
    // The lever line: above the limit fewer buy; below it as many buy at a lower price; at it, none (either way trades). None while the
    // price of the running sale is locked.
    locked && open ? null : judged > full ? t(HUB_LOC.moneyPassTipLower) : judged < full ? t(HUB_LOC.moneyPassTipRaise) : null,
    <LocText key="l" entry={HUB_FMT.moneyPassTipLimit} args={{ N: numArg(Math.ceil((PASS_FULL_AT + PASS_SPAN) * guestWorth(worth, most) / worth * (counted > 0 ? ticket / counted : 1) - 1e-9), Unit.Integer) }} />,
    !!l && l.passSeasonPct >= 0 && l.passSeasonPct !== 100 && <LocText key="w" entry={HUB_FMT.moneyPassTipSeasonWorth} args={{ PCT: numArg(l.passSeasonPct, Unit.Percentage) }} />,
    t(HUB_LOC.moneyPassTipLocked),
    locked && seasonMonth === 0 && <LocText key="n" entry={HUB_FMT.moneyPassTipSeasonNext} args={{ MONTH: monthName(firstMonth - 1, t) }} />,   // a year from now
    locked && seasonMonth !== 0 && <LocText key="s" entry={HUB_FMT.moneyPassTipSeason} args={{ MONTH: monthName(firstMonth - 1, t) }} />,
    !!l && t(l.planOnDefault ? HUB_LOC.moneyPassTipPool : HUB_LOC.moneyPassTipOwnPlan),
    t(HUB_LOC.moneyPassTipResidents),
  ]} />;
  // While this season's locked plan is on sale the heading has its price, and the slider has a line of its own: the next season's price and months.
  // An edit never changes which: a locked plan's sale month does not follow the controls.
  const nextLine = locked && win !== null && (win.phase === "opening" || win.phase === "stepped");
  // Else the slider's price, named by the plan it sets: the next season's once this season's is locked. An automatic price says so (the tooltip says how
  // it came about). The season months are not known (no live row, no city month): the one line carries the word
  const first = nextLine
    ? <LocText entry={HUB_FMT.moneyPassLineNow} args={{ PRICE: open ? numArg(now, Unit.Money) : DASH }} />
    : automatic && win
    ? locked
      ? <LocText entry={HUB_FMT.moneyPassLineAutoNext} args={{ PRICE: numArg(early, Unit.Money) }} />
      : <LocText entry={HUB_FMT.moneyPassLineAuto} args={{ PRICE: numArg(early, Unit.Money) }} />
    : win
    ? locked
      ? <LocText entry={HUB_FMT.moneyPassLineNext} args={{ PRICE: numArg(early, Unit.Money) }} />
      : <LocText entry={HUB_FMT.moneyPassLine} args={{ PRICE: numArg(early, Unit.Money) }} />
    : <LocText entry={HUB_FMT.moneyPassLineDemand} args={{ PRICE: numArg(early, Unit.Money), WORD: word }} />;
  // the track colors: the price paid now at a dragged early price while this season follows the slider, else that early price itself
  const at = win ? Math.min(lastBit(next.saleMask), Math.max(firstBit(next.saleMask), seasonMonth)) : 0;
  const heat = (v: number): readonly [number, number] => demandHeat(factorPct(!locked && open
    ? guestPassDemand(l?.budgets, priceInMonth({ ...next, early: v }, at), ticket, valueLeft, worth) : guestPassDemand(l?.budgets, v, ticket, 1, worth)));
  const riseShown = rise.base === riseNow ? rise.v : riseNow;
  const plan = sanitizePlan(next);
  // hubfix: two blocks (two pager rows): the prices, then the months and the sale lines. One block was taller than a page at text scale 1.5.
  return (
    <>
    <div className={styles.priceBlock}>
      <div className={styles.priceHead}>
        <Tip tip={tip}>
          <div className={cx(styles.priceRowText, styles.priceHeadText)}>{first}</div>
        </Tip>
        <UseDefault label={t(HUB_LOC.moneyUseDefaultPass)} live={!!l && l.planOwn} onSelect={() => hubTriggers.setAreaUseDefault(sign, 2)} />
      </div>
      {nextLine && (
        <div className={styles.priceRowText}>
          <LocText entry={HUB_FMT.moneyPassNext} args={{
            PRICE: numArg(clampPassPrice(next.early), Unit.Money),
            MONTH: monthName(calendarMonthOf(firstBit(plan.saleMask), firstMonth), t),
            MONTH2: monthName(calendarMonthOf(lastBit(plan.saleMask), firstMonth), t),
          }} />
        </div>
      )}
      <Slider wide stops={PASS_PRICE_STOPS} value={base} heat={heat} disabled={ticketsOff}
        format={(v) => numArg(v, Unit.Money)} samples={[]} onShown={onShown} onCommit={(v) => hubTriggers.setAreaPassEarly(sign, v)} />
      <div className={styles.priceRowText}>
        {riseShown > 0 ? <LocText entry={HUB_FMT.moneyRiseLine} args={{ PCT: numArg(riseShown, Unit.Percentage) }} /> : t(HUB_LOC.moneyRiseNone)}
      </div>
      <Slider wide stops={RISE_STOPS} value={riseNow} format={(v) => numArg(v, Unit.Percentage)} samples={[]} disabled={ticketsOff}
        onShown={onRise} onCommit={(v) => hubTriggers.setAreaPassRise(sign, v)} />
    </div>
      <div className={styles.priceBlock}>
      <MonthStrip plan={plan} seasonMonth={seasonMonth} firstMonth={firstMonth} off={ticketsOff}
        winterMask={l ? winterMonthMask(l.winterStart, l.winterEnd) : 0}
        onPick={(p) => hubTriggers.setAreaPassMonths(sign, planMonthsArg(p))} t={t} />
      <SaleLine win={win} now={now} locked={locked} ticketsOff={ticketsOff} saleMask={win && win.phase === "closed" ? plan.saleMask : inForce.saleMask} firstMonth={firstMonth} risePct={inForce.risePct}
        word={word} valueLeftPct={open && l ? l.valueLeftPct : 100}
        held={l && l.passLimit >= 0 ? l.passesInForce : -1} limit={l ? l.passLimit : -1} limitBy={l ? l.passLimitBy : 0}
        soldOut={passesSoldOut(l, win)} noLift={passesNoLift(l, win)} t={t} />
      {rows.map((r) => {
        const there = shut.find((o) => sameEntity(o.sign, r.sign));
        return there && <div key={entityId(r.sign)} className={cx(styles.priceRowText, styles.priceRowWraps)}>
          <LocText entry={HUB_FMT.moneyPassNotGood} args={{ AREA: r.name, PRICE: numArg(there.passEarly, Unit.Money) }} />
        </div>;
      })}
      <DestLine city={city} ticket={paid} price={inForce.early} tolerance={l && l.dayWorthPct > 0 ? l.priceTolerance : -1} worth={worth} counted={counted} t={t} />
    </div>
    </>
  );
}

/** What sets the pass limit, by ResortLive.passLimitBy (C# SkiDayLimit). */
const LIMIT_BY: Readonly<Record<number, LocEntry>> = { 1: HUB_LOC.moneySaleTipTrails, 2: HUB_LOC.moneySaleTipLodges, 4: HUB_LOC.moneySaleTipLifts };
/** The sold-out line, by the same number. */
const SOLD_OUT_BY: Readonly<Record<number, (args: Record<string, string | JSX.Element>) => JSX.Element>> = {
  1: (args) => <LocText entry={HUB_FMT.moneySaleOutTrails} args={args} />,
  2: (args) => <LocText entry={HUB_FMT.moneySaleOutLodges} args={args} />,
  4: (args) => <LocText entry={HUB_FMT.moneySaleOutLifts} args={args} />,
};

/** The residents' pass sale of this season's plan (hubRules.planWindow = C# SkiPassPlanRules): the price paid
 *  now and the last month it holds, with the demand word of that price. `locked` (a pass is sold): that price is fixed, the slider sets the
 *  next season's. Out of the sale: the months of the next sale (`saleMask`: this season's before its run, the next season's after it). The tooltip names the
 *  next rise, the passes in force with their limit (`held`, `limit`), what sets that limit (`limitBy`: only the trails, the lodges or the
 *  lifts can raise it while a sale runs, its price is locked) and, late in the sale, what a pass
 *  is still worth (`valueLeftPct`). Once the sale has stopped at the limit (`soldOut`) a second line says so with both numbers, and while no lift was open for a full day (`noLift`) one says that nothing is sold. The line always holds its place: "–" while the season's months
 *  are not known, and with lift tickets off the line says there is no pass sale. `now` = hubRules.passPriceNow, 0 = nothing is sold yet. */
function SaleLine({ win, now, locked, ticketsOff, saleMask, firstMonth, risePct, word, valueLeftPct, held, limit, limitBy, soldOut, noLift, t }: {
  win: PlanWindow | null; now: number; locked: boolean; ticketsOff: boolean; saleMask: number; firstMonth: number; risePct: number; word: string; valueLeftPct: number;
  held: number; limit: number; limitBy: number; soldOut: boolean; noLift: boolean; t: Translate;
}): JSX.Element {
  if (ticketsOff) return <div className={styles.priceRowText}>{t(HUB_LOC.moneySaleTicketsOff)}</div>;
  if (!win) return <div className={styles.priceRowText}>{DASH}</div>;
  const selling = win.phase === "opening" || win.phase === "stepped", open = selling && now > 0;
  const room = open && !noLift && held >= 0 && limit >= 0;
  const line = selling && !open
    ? t(HUB_LOC.moneySaleNone)
    : selling
      ? locked
        ? <LocText entry={HUB_FMT.moneySaleFixed} args={{ PRICE: numArg(now, Unit.Money), MONTH: monthName(win.through, t), WORD: word }} />
        : <LocText entry={HUB_FMT.moneySaleOpening} args={{ PRICE: numArg(now, Unit.Money), MONTH: monthName(win.through, t), WORD: word }} />
      : <LocText entry={HUB_FMT.moneySaleClosed} args={{ MONTH: monthName(calendarMonthOf(firstBit(saleMask), firstMonth), t),
        MONTH2: monthName(calendarMonthOf(lastBit(saleMask), firstMonth), t), WORD: word }} />;
  return (
    <Tip tip={<TipLines lines={[
      t(HUB_LOC.moneySaleTip),
      open && win.next > 0 && <LocText key="s" entry={HUB_FMT.moneySaleTipStep} args={{
        PCT: numArg(risePct, Unit.Percentage), MONTH: monthName(win.through, t), PRICE2: numArg(win.next, Unit.Money) }} />,
      open && valueLeftPct >= 0 && valueLeftPct < 100 && <LocText key="v" entry={HUB_FMT.moneySaleTipValueLeft} args={{
        PCT: numArg(valueLeftPct, Unit.Percentage) }} />,
      room && <LocText key="r" entry={HUB_FMT.moneySaleTipRoom} args={{
        N: numArg(held, Unit.Integer), MAX: numArg(limit, Unit.Integer) }} />,
      room && t(HUB_LOC.moneySaleTipMade),
      room && LIMIT_BY[limitBy] && t(LIMIT_BY[limitBy]),
    ]} />}>
      <div>
        <div className={styles.priceRowText}>{line}</div>
        {soldOut && SOLD_OUT_BY[limitBy] && (
          <div className={cx(styles.priceRowText, styles.soldOutText)}>
            {SOLD_OUT_BY[limitBy]({ N: numArg(held, Unit.Integer), MAX: numArg(limit, Unit.Integer) })}
          </div>
        )}
        {open && noLift && <div className={cx(styles.priceRowText, styles.soldOutText)}>{t(HUB_LOC.moneySaleNoLift)}</div>}
      </div>
    </Tip>
  );
}

/** The destination pass of tourist parties (hubRules.destFee / destSharePct = C# SkiPassRules): its day fee and the share of
 *  tourist parties on one at this area's price tolerance. Tooltip: the fee rule, the share rule, and the lever line (the pass
 *  price, or the ticket once the fee is at destFeeMax). `ticket` = the area's ticket, `counted` = the part of it the pass is judged against, `price` = this season's early price (C# DestFee of the plan in force).
 *  the line always holds its place, with "–" for the fee and the share while there is none (lift tickets off). */
function DestLine({ city, ticket, price, tolerance, worth, counted, t }: {
  city: CityStats; ticket: number; price: number; tolerance: number; worth: number; counted: number; t: Translate;
}): JSX.Element {
  const fee = destFee(price, ticket);
  // -1 = the area's price tolerance is not known yet (before the first ski-day pass after a load): the line keeps its place and
  // shows "–" for the share, not the low share of tolerance 0
  const unknown = tolerance < 0;
  const pct = destSharePct(city.passShare, price, ticket, unknown ? 0 : tolerance, worth, counted);
  if (fee <= 0 || pct < 0) {
    return (
      <div className={styles.priceRowText}>
        <LocText entry={HUB_FMT.moneyDestLine} args={{ FEE: DASH, PCT: DASH }} />
      </div>
    );
  }
  const tip = <TipLines lines={[
    t(HUB_LOC.moneyDestTipFee),
    t(HUB_LOC.moneyDestTipShare),
    fee >= destFeeMax(ticket) ? t(HUB_LOC.moneyDestTipFull) : t(HUB_LOC.moneyDestTipRaise),
  ]} />;
  return (
    <Tip tip={tip}>
      <div className={styles.priceRowText}>
        <LocText entry={HUB_FMT.moneyDestLine} args={{ FEE: numArg(fee, Unit.Money), PCT: unknown ? DASH : numArg(pct, Unit.Percentage) }} />
      </div>
    </Tip>
  );
}

/** The Prices fold's heading value: the ticket price that is set, also while the fold is open. */
function ticketFoldValue(price: number, t: Translate): ReactNode {
  if (price < 0) return DASH;
  return price === 0 ? t(HUB_LOC.moneyTicketsOff) : <LocText entry={HUB_FMT.foldTicket} args={{ PRICE: numArg(price, Unit.Money) }} />;
}

/** The Season pass fold's heading value: the valid passes, with the area's limit while it has room for them (hubRules.passFold). */
function passFoldValue(l: ResortLive | null): ReactNode {
  const v = passFold(l);
  if (!v) return DASH;
  return v.max > 0
    ? <LocText entry={HUB_FMT.foldPassesOf} args={{ N: numArg(v.sold, Unit.Integer), MAX: numArg(v.max, Unit.Integer) }} />
    : <LocText entry={HUB_FMT.foldPasses} args={{ N: numArg(v.sold, Unit.Integer) }} />;
}

function SignMoney({ row, l, city, build, feats, problems, samples, t }: {
  row: ResortRow; l: ResortLive | null; city: CityStats; build: readonly BuildItem[]; feats: RunFeatureSet;
  problems: readonly ProblemRow[]; samples: NumberSamples; t: Translate;
}): JSX.Element {
  const month = monthName(city.month, t);
  const waiting = convertWaiting(useValue(convert$));   // why the resort closed the school (hubRules.closedWhy)
  const passes = city.passShare > 0 || passesShown(l, city);
  const school = schoolState(l, problems, row.sign, schoolBuiltOf(build));
  return (
    <>
      {/* the view's named parts (PagePart, the pager's forward button) */}
      <PagePart name={t(HUB_LOC.pageMoneyPrices)} />
      <MoneyHeader l={l} month={month} samples={samples} t={t} />
      {/* what the player sets, above what came of it. The pass plan is set once a year and is the tallest block: a fold of its own, so the
          month's result stays on the first page. */}
      <Fold view="money" id="prices" header label={t(HUB_LOC.sectionPrices)} value={ticketFoldValue(hubPrice(city) < 0 ? -1 : areaTicketOf(l, city), t)}>
      <PriceLine sign={row.sign} own={!!l && l.ticketOwn} auto={city.ticketAuto} waits={!!l && l.ticketWaits} nextSeason={(l && l.seasonFirstMonth >= 1 ? l.seasonFirstMonth : city.seasonFirstMonth) - 1} price={hubPrice(city) < 0 ? -1 : areaTicketOf(l, city)}
        tolerance={l ? l.priceTolerance : -1} worth={l && l.dayWorthPct > 0 ? dayWorth(l) : 0} budgets={l?.budgets} passPrice={l && l.passEarly > 0 ? l.passEarly : city.passPrice} passShare={city.passShare} mode={priceLineMode(row, l)} t={t} />
      {l && school !== "none" && school !== "unknown" && (
        <LessonPrice sign={row.sign} own={l.lessonOwn} price={l.areaLesson} normal={l.lessonDefault} t={t}
          judged={judgedShare(l)}>
          <UseDefault label={t(HUB_LOC.moneyUseDefaultLesson)} live={l.lessonOwn} onSelect={() => hubTriggers.setAreaUseDefault(row.sign, 3)} />
        </LessonPrice>
      )}
      </Fold>
      {/* with the pass option off, the fold stays while passes of the season are left (passesShown): its rows, no plan */}
      {passes && <PagePart name={t(HUB_LOC.pageMoneyPass)} />}
      {passes && (
        <Fold view="money" id="pass" header label={t(HUB_LOC.sectionPass)} value={passFoldValue(l)}>
          {city.passShare > 0 && <PassLine sign={row.sign} city={city} l={l} t={t} />}
          <PassRows l={l} month={month} samples={samples} t={t} />
        </Fold>
      )}
      <PagePart name={t(HUB_LOC.pageMoneyIncome)} />
      <Fold view="money" id="income" header label={t(HUB_LOC.sectionIncome)}
        value={<Cell samples={samples}>{incomeValue(l ? l.incomeMonth ?? -1 : -1)}</Cell>}>
      <TicketsRow l={l} price={areaTicketOf(l, city)} samples={samples} month={city.month} t={t} />
      {city.parkDistrictBuildings > 0 && <SubLine>{t(HUB_LOC.moneyNoteDistrict)}</SubLine>}
      <LodgeSpendRow l={l} city={city} samples={samples} t={t} />
      <LessonRow l={l} city={city} school={school} why={closedWhy(l, waiting)} samples={samples} t={t} />
      <PassesMonthRow l={l} city={city} samples={samples} t={t} />
      </Fold>
      <PagePart name={t(HUB_LOC.pageMoneyCosts)} />
      <Fold view="money" id="costs" header label={t(HUB_LOC.sectionCosts)}
        value={<Cell samples={samples}>{costValue(l ? l.costsMonth ?? -1 : -1)}</Cell>}>
      <LiftsRow row={row} l={l} build={build} samples={samples} t={t} />
      <RunsRow l={l} feats={feats} samples={samples} t={t} />
      <BusRow l={l} city={city} samples={samples} t={t} />
      <SoFarRow label={t(HUB_LOC.moneyRowBuildings)} value={l ? l.buildingsSoFar : -1} rateNow={l ? l.buildingsMonth : -1} l={l}
        samples={samples} t={t} />
      <SoFarRow label={t(HUB_LOC.moneyRowWages)} value={l ? l.wagesSoFar : -1} rateNow={l ? l.wagesMonth : -1} l={l}
        samples={samples} t={t} extra={t(HUB_LOC.moneyTipOffSeason)} />
      {city.realisticWorkplaces && <SubLine>{t(HUB_LOC.moneyNoteRwh)}</SubLine>}
      </Fold>
      <PagePart name={t(HUB_LOC.pageMoneyNet)} />
      <Divider />
      <NetRow l={l} samples={samples} t={t} />
      {/* below the month's result, so that one keeps its place on the first page */}
      <SeasonLink sign={row.sign} t={t} />
    </>
  );
}

/** Not linked: Net = -(lift charge + run upkeep booked for Not linked). The Runs row shows only while it holds money (so the rows
 *  still sum to the Net). */
function UnlinkedMoney({ row, l, city, build, samples, t }: {
  row: ResortRow; l: ResortLive | null; city: CityStats; build: readonly BuildItem[]; samples: NumberSamples; t: Translate;
}): JSX.Element {
  return (
    <>
      <MoneyHeader l={l} month={monthName(city.month, t)} samples={samples} t={t} />
      <LiftsRow row={row} l={l} build={build} samples={samples} t={t} />
      {l && l.runCostMonth > 0 && <RunsRow l={l} feats={featuresOf([])} samples={samples} t={t} />}
      <Divider />
      <NetRow l={l} samples={samples} t={t} />
      <Divider />
      <div className={styles.noteArea}>
        <div className={styles.note2}>{t(HUB_LOC.unlinkedMoney)}</div>
      </div>
    </>
  );
}

export function MoneyView(): JSX.Element {
  const t = useT();
  const samples = useNumberSamples();
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const live = useValue(resortLive$);
  const city = useValue(city$);
  const build = useValue(build$);
  const runs = useValue(runs$);
  const problems = useValue(problems$);  // the school's state (hubRules.schoolState) for the Lessons row

  const cur = currentResort(resortEntries(resorts), selected);
  const row = cur.row;
  if (!row) return <div className={styles.dimLine}>{DASH}</div>;
  const l = liveOf(live, cur.isUnlinked ? null : row.sign);
  if (cur.isUnlinked) return <UnlinkedMoney row={row} l={l} city={city} build={build} samples={samples} t={t} />;
  return <SignMoney row={row} l={l} city={city} build={build} feats={featuresOf(runsOf(runs, row.sign))} problems={problems} samples={samples} t={t} />;
}
