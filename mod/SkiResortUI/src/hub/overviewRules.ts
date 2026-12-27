/*
 * src/hub/overviewRules.ts - the pure rules of the Overview (OverviewPage.tsx, WorthALook.tsx): which faults and hints it lists and in what
 * order, the steps to the first ski day, the reason line under the status, the largest cost and the ski months of the chart.
 * A fault is a problem row of severity 2 or 3. It cannot be hidden. A hint is everything else: rows of severity 1, the season's findings,
 * missed grooming. Every worth is a number C# sent.
 * tools/test-hub-rules.js holds the oracles.
 */
import { AVALANCHE_MORNING, LIFT_STATE, PROBLEM, SEASON_FINDING, SNOW_LOAD, sameEntity } from "../bindings";
import type { AvalancheMorning, BuildItem, BuildItemId, CityStats, HiddenHintsArea, HistoryArea, LiftRow, OpeningGuide, ProblemRow, ResortLive, ResortRow, SeasonFinding, SnowLoad } from "../bindings";
import type { Entity } from "cs2/utils";
import { findBuildItem } from "./buildItems";
import { bandRowsOf, bandRowsShown, closedSeasonLine, foldBandRows, gainShown, liftsIdleNow, liveOf, netRowShown, netRows, nightLiftIds, problemVariant, seasonOpenMonth, todaySummer, trailsBySnow, trailsOf } from "./hubRules";
import type { BandRow, NetRowId } from "./hubRules";
import { liftsOf } from "./resortData";
import { CARD_HINT } from "./starRules";

/** At most this many rows show closed. The others stand under "N more". */
export const LOOK_ROWS = 3;

/** What a row is worth. attraction: points a repair adds. month: money a month. season: money of the last season. guests: percent. */
export interface LookWorth { kind: "attraction" | "month" | "season" | "guests"; value: number }

export type LookRow =
  | { kind: "problem"; id: string; fault: boolean; band: BandRow; worth: LookWorth | null }
  | { kind: "finding"; id: string; fault: false; finding: SeasonFinding; worth: LookWorth | null }
  | { kind: "grooming"; id: string; fault: false; missed: number; worth: LookWorth }
  | { kind: "card"; id: string; fault: false; guests: number; season: number; running: boolean; worth: null }
  | { kind: "danger"; id: string; fault: true; worth: null }
  | { kind: "bare"; id: string; fault: false; loads: readonly SnowLoad[]; worth: null }
  | { kind: "area"; id: string; fault: true; area: ResortRow; problem: ProblemRow; worth: null };

/** A name as a short id: letters and digits, the same in every session (C# HiddenHintRules.IsId takes 16). */
export function hintId(kind: string, code: number, name: string): string {
  let h = 0x811c9dc5;
  for (let i = 0; i < name.length; i++) { h ^= name.charCodeAt(i); h = Math.imul(h, 0x01000193) >>> 0; }
  return `${kind}${code}${name === "" ? "" : "n" + h.toString(36)}`;
}

/** The lifts a problem row is about cost this a month now, -1 when one of them is not known. */
function liftsCost(band: BandRow, lifts: readonly LiftRow[]): number {
  const rows = band.group.length > 0 ? band.group : [band.row];
  let sum = 0;
  for (const p of rows) {
    const l = lifts.find((x) => sameEntity(x.entity, p.subject));
    if (!l || !(l.costMonth >= 0)) return -1;
    sum += l.costMonth;
  }
  return sum;
}

/** What a problem row is worth: the attraction its repair adds, else the money its lifts cost while they carry nobody. */
export function problemWorth(band: BandRow, attraction: number, lifts: readonly LiftRow[]): LookWorth | null {
  const p = band.row;
  if (attraction >= 0 && gainShown(p.ifFixed, attraction)) return { kind: "attraction", value: p.ifFixed - attraction };
  switch (p.code) {
    case PROBLEM.LiftOut: case PROBLEM.LiftRuin: case PROBLEM.LiftNoRiders: case PROBLEM.LiftNoPower: case PROBLEM.LiftUnfinished: case PROBLEM.LiftSectionMissing: case PROBLEM.LiftChairsStopped: {
      const cost = liftsCost(band, lifts);
      return cost > 0 ? { kind: "month", value: -cost } : null;
    }
    default: return null;
  }
}

/** Is calendar month `m` (0..11) inside the season that opens in `open` and ends with `close`? True while the dates are not known. */
export function inSeason(m: number, open: number, close: number): boolean {
  if (!(open >= 0) || !(close >= 0)) return true;
  return open <= close ? m >= open && m <= close : m >= open || m <= close;
}

/** A finding of the last season still says something: its months are still ski months, its lift still stands, the depot still has no line. */
export function findingHolds(f: SeasonFinding, lifts: readonly LiftRow[], depotIdle: boolean, open: number, close: number): boolean {
  if (f.kind === SEASON_FINDING.LiftNoTrail) return lifts.some((l) => sameEntity(l.entity, f.lift));
  if (f.kind === SEASON_FINDING.DepotNoLine) return depotIdle;
  for (let m = 0; m < 12; m++) if (f.monthMask & (1 << m) && inSeason(m, open, close)) return true;
  return false;
}

/** The place of a hint: avalanches that nobody prevents (a building can go), the season card (news, once a year), missed grooming first (guests stay away now), then what adds attraction, then money, then the rest. */
function hintRank(r: LookRow): number {
  if (r.kind === "bare") return -2;
  if (r.kind === "card") return -1;
  if (r.kind === "grooming") return 0;
  if (!r.worth) return 3;
  return r.worth.kind === "attraction" ? 1 : 2;
}

export interface LookInput {
  /** The area's band rows (hubRules.foldBandRows), in C#'s order */
  band: readonly BandRow[];
  findings: readonly SeasonFinding[];
  lifts: readonly LiftRow[];
  live: Pick<ResortLive, "attraction" | "attractionHeld" | "seasonOpen" | "seasonClose"> | null;
  /** The trails missed tonight and the guests that costs in percent (buildingRules.guestLossShown); 0 = none */
  missed: number;
  guestLossPct: number;
  /** hubRules.dangerShown */
  danger: number;
  /** The first steps show: they name the missing lift, trail and lodge */
  firstSteps: boolean;
  /** The season whose card waits and its guests (starRules.cardSeason). null = none */
  card: { season: number; guests: number; running: boolean } | null;
  /** The lift step is open: it names the lift that is not ready (stepProblem) */
  liftStep?: boolean;
  /** The area's trails with a high snow load, no patrol and no cannon, whose avalanche can hit a building or a lift (bareLoads) */
  bare?: readonly SnowLoad[];
  /** The other ski areas with their worst fault */
  areas: ReadonlyArray<{ area: ResortRow; problem: ProblemRow }>;
}

const FIRST_STEP_CODES: readonly number[] = [PROBLEM.NoLift, PROBLEM.NoRuns, PROBLEM.NoLodge];
/** What keeps a lift from its step. A lift of two types stays on the list: the step does not say how to mend it */
const LIFT_STEP_CODES: readonly number[] = [PROBLEM.LiftNoPower, PROBLEM.LiftSectionMissing, PROBLEM.LiftUnfinished, PROBLEM.StationsOnly];
/** "High": from here on the danger is a row of its own */
const DANGER_ROW = 3;

/** The faults, then the hints by worth. C# ranks the faults (its order stays). */
export function lookRows(x: LookInput): { faults: LookRow[]; hints: LookRow[] } {
  const attraction = x.live && !x.live.attractionHeld ? x.live.attraction : -1;
  const faults: LookRow[] = [], hints: LookRow[] = [];
  let depotIdle = false;
  const depot = x.findings.find((f) => f.kind === SEASON_FINDING.DepotNoLine);
  for (const b of x.band) {
    const p = b.row, fault = p.severity >= 2;
    if (p.code === PROBLEM.RunsRating) continue;   // it ends by itself within seconds
    if (x.firstSteps && FIRST_STEP_CODES.indexOf(p.code) >= 0) continue;
    if (x.liftStep && LIFT_STEP_CODES.indexOf(p.code) >= 0) continue;
    const isDepot = p.code === PROBLEM.DepotNoLine;
    if (isDepot) depotIdle = true;
    const worth = isDepot && depot ? { kind: "season" as const, value: -depot.cost } : problemWorth(b, attraction, x.lifts);
    const row: LookRow = { kind: "problem", id: hintId("p", p.code, p.name), fault, band: b, worth };
    (fault ? faults : hints).push(row);
  }
  if (x.danger >= DANGER_ROW) faults.push({ kind: "danger", id: "danger", fault: true, worth: null });
  for (const a of x.areas) faults.push({ kind: "area", id: `a${a.area.sign.index}`, fault: true, area: a.area, problem: a.problem, worth: null });
  if (x.bare && x.bare.length > 0) hints.push({ kind: "bare", id: "bare", fault: false, loads: x.bare, worth: null });
  if (x.card) hints.push({ kind: "card", id: CARD_HINT, fault: false, guests: x.card.guests, season: x.card.season, running: x.card.running, worth: null });
  if (x.guestLossPct > 0) hints.push({ kind: "grooming", id: "groom", fault: false, missed: x.missed, worth: { kind: "guests", value: -x.guestLossPct } });
  const open = x.live ? x.live.seasonOpen : -1, close = x.live ? x.live.seasonClose : -1;
  for (const f of x.findings) {
    if (f.kind === SEASON_FINDING.DepotNoLine || !findingHolds(f, x.lifts, depotIdle, open, close)) continue;
    const lift = x.lifts.find((l) => sameEntity(l.entity, f.lift));
    hints.push({ kind: "finding", id: hintId("f", f.kind, lift ? lift.name : ""), fault: false, finding: f, worth: { kind: "season", value: -f.cost } });
  }
  const order = hints.map((r, i) => ({ r, i, rank: hintRank(r) }));
  order.sort((a, b) => a.rank - b.rank || Math.abs(b.r.worth ? b.r.worth.value : 0) - Math.abs(a.r.worth ? a.r.worth.value : 0) || a.i - b.i);
  return { faults, hints: order.map((o) => o.r) };
}

/** The rows that count trails, lodges or ski schools. */
const COUNTED: readonly number[] = [PROBLEM.RunsUnserved, PROBLEM.RunsUnrateable, PROBLEM.RunsFlat, PROBLEM.TrailLooseEnd, PROBLEM.HazardClosed, PROBLEM.HazardDebris,
  PROBLEM.LodgesSomeOff, PROBLEM.FreeLodges, PROBLEM.LodgeNotSlopeside, PROBLEM.SummitLodgeNotLiftServed, PROBLEM.SchoolsNotLinked];

/** How many trails, lodges or ski schools a hint counts, -1 = none. A hint that is put aside shows again when there are more. */
export function hintCount(r: LookRow): number {
  return r.kind === "bare" ? r.loads.length : r.kind === "problem" && COUNTED.indexOf(r.band.row.code) >= 0 ? Math.max(r.band.group.length, r.band.row.count, 1) : -1;
}

/** Trails closed for avalanches: the x puts the row aside for today only. C# HiddenHintRules.ForToday. */
export function forToday(r: LookRow): boolean {
  return r.kind === "problem" && (r.band.row.code === PROBLEM.HazardClosed || r.band.row.code === PROBLEM.HazardDebris);
}

/** How long a hint is put aside. `until`: the month key it comes back in, -1 = the next day */
export interface PutAside { until: number }

/** The hint is put aside now: the player's x, and no more trails or buildings since. null = it shows. */
export function putAside(r: LookRow, area: Pick<HiddenHintsArea, "ids" | "until" | "counts"> | null): PutAside | null {
  const i = area && !r.fault ? area.ids.indexOf(r.id) : -1;
  if (!area || i < 0) return null;
  return area.counts[i] >= 0 && hintCount(r) > area.counts[i] ? null : { until: area.until[i] };
}

/** What the list draws: the rows at the top, the ones under "N more", the hidden ones. With a fault of this area on the list
 *  the hints step back, but not the one of an avalanche that can hit a building. `fresh`: put aside since the page opened. Such a row keeps its place, for Undo. */
export function lookLayout(rows: { faults: readonly LookRow[]; hints: readonly LookRow[] }, area: Parameters<typeof putAside>[1], fresh: (id: string) => boolean): {
  top: LookRow[]; more: LookRow[]; hidden: LookRow[];
} {
  const away = (r: LookRow): boolean => putAside(r, area) !== null && !fresh(r.id);
  const gone = rows.hints.filter(away), hints = rows.hints.filter((r) => !away(r));
  const all: LookRow[] = [...rows.faults, ...hints];
  const own = rows.faults.some((r) => r.kind !== "area");
  const cut = own ? Math.min(rows.faults.length, LOOK_ROWS) + (hints.length > 0 && hints[0].kind === "bare" ? 1 : 0) : LOOK_ROWS;
  return { top: all.slice(0, cut), more: all.slice(cut), hidden: gone };
}

/** The worst fault of one ski area as its band row, null while nothing is wrong. A new area is no fault. `counts`: the liftRiders rows of this area,
 *  null when they are not known. */
export function areaFault(area: ResortRow, problems: readonly ProblemRow[], lifts: readonly LiftRow[], live: ResortLive | null,
  counts: Parameters<typeof nightLiftIds>[0]): BandRow | null {
  const rows = bandRowsShown(bandRowsOf(problems, area.sign), liftsIdleNow(lifts, nightLiftIds(counts), todaySummer(live)));
  return foldBandRows(rows).find((b) => b.row.severity >= 2 && problemVariant(b.row) !== null
    && !(FIRST_STEP_CODES.indexOf(b.row.code) >= 0 && stepsMissing(area, lifts))) ?? null;
}

/** The month's guests and money are known: they come from the save, also before a city loaded paused has run (open trails and snow do not). */
export function monthKnown(l: ResortLive | null | undefined): l is ResortLive {
  return !!l && (l.runsOpen >= 0 || l.guestsThisMonth >= 0);
}

/** The guests and the net of the month over all ski areas. A sum with a term that is not known yet is not known (-1, null). */
export function areasTotal(signs: readonly ResortRow[], live: readonly ResortLive[]): { guests: number; net: number | null } {
  let guests = 0, net: number | null = 0;
  for (const r of signs) {
    const l = liveOf(live, r.sign);
    guests = guests < 0 || !l || !(l.guestsThisMonth >= 0) ? -1 : guests + l.guestsThisMonth;
    net = net === null || !monthKnown(l) ? null : net + l.netMonth;
  }
  return { guests, net };
}

/** The worst fault of each other ski area (kind 0 rows), in the areas' order. SkiingOff is the same in every area: the shown one says it. */
export function otherAreaFaults(resorts: readonly ResortRow[], problems: readonly ProblemRow[], lifts: readonly LiftRow[], live: readonly ResortLive[],
  shown: ResortRow | null): Array<{ area: ResortRow; problem: ProblemRow }> {
  const out: Array<{ area: ResortRow; problem: ProblemRow }> = [];
  const own = shown && shown.kind === 0 ? problems.filter((p) => p.code !== PROBLEM.SkiingOff) : problems;
  for (const area of resorts) {
    if (area.kind !== 0 || (shown && sameEntity(area.sign, shown.sign))) continue;
    const worst = areaFault(area, own, liftsOf(lifts, area.sign), liveOf(live, area.sign), null);
    if (worst) out.push({ area, problem: worst.row });
  }
  return out;
}

// ---- the avalanche morning ----------------------------------------------------------------------

/** Trails wait for a choice: nobody chose and a blast still helps. The launcher's mark. A quiet morning does not ask. */
export const morningAsks = (m: AvalancheMorning): boolean => !m.quiet && m.choice === AVALANCHE_MORNING.None && m.blastMin >= 0;

/** The mornings the Overview of `sign` shows: its own (null: none), and those of other areas that wait for a choice. */
export function morningsOf(rows: readonly AvalancheMorning[], resorts: readonly ResortRow[], sign: Entity): {
  own: AvalancheMorning | null; away: Array<{ m: AvalancheMorning; area: ResortRow }>;
} {
  let own: AvalancheMorning | null = null;
  const away: Array<{ m: AvalancheMorning; area: ResortRow }> = [];
  for (const m of rows) {
    if (sameEntity(m.sign, sign)) { own = m; continue; }
    const area = morningAsks(m) ? resorts.find((r) => r.kind === 0 && sameEntity(r.sign, m.sign)) : undefined;
    if (area) away.push({ m, area });
  }
  return { own, away };
}

/** A large avalanche waits for the player's choice. The launcher's mark. */
export const loadAsks = (l: SnowLoad): boolean => l.state === SNOW_LOAD.Asks;

/** The trails with a high snow load that the Overview of `sign` shows: its own while they ask or wait for the ordered blast, and one row for each other
 *  area that asks. `many`: the questions of this area when there is more than one, so they are one row and not in `own`; else empty. */
export function loadsOf(rows: readonly SnowLoad[], resorts: readonly ResortRow[], sign: Entity): {
  own: SnowLoad[]; many: SnowLoad[]; away: Array<{ l: SnowLoad; n: number; area: ResortRow }>;
} {
  const here = rows.filter((l) => sameEntity(l.sign, sign)), asks = here.filter(loadAsks), many = asks.length > 1 ? asks : [];
  const own = here.filter((l) => (loadAsks(l) && many.length === 0) || l.state === SNOW_LOAD.Ordered);
  const away = resorts.filter((r) => r.kind === 0 && !sameEntity(r.sign, sign))
    .map((area) => ({ area, of: rows.filter((l) => loadAsks(l) && sameEntity(l.sign, area.sign)) })).filter((x) => x.of.length > 0).map((x) => ({ l: x.of[0], n: x.of.length, area: x.area }));
  return { own, many, away };
}

/** The trails of `sign` where nobody clears a high snow load and an avalanche can hit a building or a lift. */
export const bareLoads = (rows: readonly SnowLoad[], sign: Entity): SnowLoad[] =>
  rows.filter((l) => l.state === SNOW_LOAD.Bare && sameEntity(l.sign, sign) && l.buildings + l.lifts > 0);

// ---- the first steps ----------------------------------------------------------------------------

/** Both stations and the line between them stand. ResortRow.liftRows counts a lone station too. */
export function liftComplete(l: LiftRow): boolean {
  return l.state === LIFT_STATE.Running || l.state === LIFT_STATE.Static;
}

/** The area has a complete lift with power (`lifts` = the lifts of this area). */
export function liftDone(lifts: readonly LiftRow[]): boolean {
  return lifts.some((l) => liftComplete(l) && l.powered);
}

/** Trails stand, but the lifts with power reach none of them: no guest can ski. Before the first such lift nothing is known about it. */
export function trailElsewhere(row: ResortRow | null, lifts: readonly LiftRow[]): boolean {
  return !!row && row.runs > 0 && liftDone(lifts) && !lifts.some((l) => liftComplete(l) && l.powered && l.reaches !== false);
}

/** An area without a lift with power, a trail it reaches or a lodge has never opened: the first steps show. */
export function stepsMissing(row: ResortRow | null, lifts: readonly LiftRow[]): boolean {
  return !!row && row.kind === 0 && (!liftDone(lifts) || row.runs <= 0 || trailElsewhere(row, lifts) || row.lodges <= 0);
}

/** The area had a guest in a stored month: it is no new area, even without a lodge now. */
export function everRan(history: readonly HistoryArea[], sign: Entity | null): boolean {
  const h = sign ? history.find((x) => x && sameEntity(x.sign, sign)) : undefined;
  return !!h && (h.tourists.some((n) => n > 0) || h.residents.some((n) => n > 0));
}

/** The example of a first lift and a first trail, its price at C#'s prices. */
export const FIRST_LIFT_KM = 0.5;
export const FIRST_TRAIL_HA = 2;
const LIFT_IDS: ReadonlyArray<readonly [type: string, base: BuildItemId, top: BuildItemId, line: BuildItemId]> = [
  ["tbar", "baseStationTbar", "topStationTbar", "liftTbar"],
  ["fixedGrip", "baseStation", "topStation", "lift"],
  ["detachable", "baseStationDetachable", "topStationDetachable", "liftDetachable"],
  ["gondola", "baseStationGondola", "topStationGondola", "liftGondola"],
];
const LODGE_IDS: readonly BuildItemId[] = ["lodge", "lodgeHut", "lodgeMid"];

/** C# ReasonKeyNoSign: what the guide's own first step unlocks. */
const REASON_NO_SIGN = "SkiResort.Hub.REASON[NoSign]";

/** A price C# sent and the player can pay on the way to a first ski day, 0 = not known or locked by anything but the missing sign. */
function priceOf(build: readonly BuildItem[], id: BuildItemId, of: (i: BuildItem) => number | undefined): number {
  const item = findBuildItem(build, id), v = item && (!item.locked || item.reason === REASON_NO_SIGN) ? of(item) : undefined;
  return v !== undefined && v > 0 ? v : 0;
}

/** What the lift step still costs: the stations that miss and the line that misses, of the type that was begun; else the cheapest lift. 0 = nothing to
 *  buy (it stands), -1 = not known. */
function liftLeft(lifts: readonly LiftRow[], build: readonly BuildItem[]): number {
  if (lifts.some(liftComplete)) return 0;
  const begun = lifts.find((l) => l.state !== LIFT_STATE.StationsOnly) ?? lifts[0], ids = begun && LIFT_IDS.find((x) => x[0] === begun.type);
  const whole = firstLift(build);
  if (!ids) return whole ? whole.price : -1;
  const same = lifts.filter((l) => l.type === begun.type), km = Math.max(0, FIRST_LIFT_KM - Math.max(...same.map((l) => l.lengthM || 0)) / 1000);
  const base = same.some((l) => l.hasBase) ? 0 : priceOf(build, ids[1], (i) => i.cost) || -1, top = same.some((l) => l.hasTop) ? 0 : priceOf(build, ids[2], (i) => i.cost) || -1;
  const perKm = km > 0 ? priceOf(build, ids[3], (i) => i.costPerKm) || -1 : 0;
  return base < 0 || top < 0 || perKm < 0 ? -1 : base + top + perKm * km;
}

/** The cheapest lift of FIRST_LIFT_KM that can be built now, null while no price is known. */
export function firstLift(build: readonly BuildItem[]): { type: string; price: number } | null {
  let best: { type: string; price: number } | null = null;
  for (const [type, base, top, line] of LIFT_IDS) {
    const b = priceOf(build, base, (i) => i.cost), u = priceOf(build, top, (i) => i.cost), km = priceOf(build, line, (i) => i.costPerKm);
    if (b === 0 || u === 0 || km === 0) continue;
    const price = b + u + km * FIRST_LIFT_KM;
    if (!best || price < best.price) best = { type, price };
  }
  return best;
}

export function firstTrail(build: readonly BuildItem[]): { price: number } | null {
  const ha = priceOf(build, "runGroomed", (i) => i.pricePerHa);
  return ha > 0 ? { price: ha * FIRST_TRAIL_HA } : null;
}

export function firstLodge(build: readonly BuildItem[]): { id: BuildItemId; price: number } | null {
  let best: { id: BuildItemId; price: number } | null = null;
  for (const id of LODGE_IDS) {
    const price = priceOf(build, id, (i) => i.cost);
    if (price > 0 && (!best || price < best.price)) best = { id, price };
  }
  return best;
}

export type StepKey = "sign" | "lift" | "trail" | "lodge" | "skier";
/** price 0 = nothing to buy, -1 = not known */
export interface FirstStep { key: StepKey; done: boolean; price: number }

/** The way to the first ski day, in order. `row` null = no Welcome Sign yet. `skier`: the opening guide, which ends with the first skier. */
export function firstSteps(row: ResortRow | null, lifts: readonly LiftRow[], build: readonly BuildItem[], skier: boolean): FirstStep[] {
  const steps: FirstStep[] = [
    { key: "sign", done: !!row, price: row ? 0 : priceOf(build, "sign", (i) => i.cost) },
    { key: "lift", done: liftDone(lifts), price: liftLeft(lifts, build) },
    { key: "trail", done: !!row && row.runs > 0 && !trailElsewhere(row, lifts), price: firstTrail(build)?.price ?? -1 },
    { key: "lodge", done: !!row && row.lodges > 0, price: firstLodge(build)?.price ?? -1 },
  ];
  if (skier) steps.push({ key: "skier", done: false, price: 0 });
  return steps;
}

/** The one step the guide asks for: the first that is not done. */
export function nextStep(steps: readonly FirstStep[]): StepKey | null {
  return steps.find((s) => !s.done)?.key ?? null;
}

/** What the missing first steps cost together, 0 while a price is not known. A lift that only needs power costs nothing. */
export function firstCost(row: ResortRow | null, lifts: readonly LiftRow[], build: readonly BuildItem[]): number {
  const open = firstSteps(row, lifts, build, false).filter((s) => !s.done);
  return open.some((s) => s.price < 0) ? 0 : open.reduce((a, s) => a + s.price, 0);
}

/** The area shows the first steps: one of them misses and it never ran, or the city still waits for its first skier. */
export function stepsShown(guide: OpeningGuide, row: ResortRow | null, lifts: readonly LiftRow[], history: readonly HistoryArea[]): boolean {
  return !!row && row.kind === 0 && (guide.steps || (stepsMissing(row, lifts) && !everRan(history, row.sign)));
}

/** The row that says why the lift of the open lift step is not ready: no power first (nothing is left to build), else C#'s first. */
export function stepProblem(problems: readonly ProblemRow[], sign: Entity, lifts: readonly LiftRow[]): ProblemRow | null {
  if (liftDone(lifts)) return null;
  const rows = problems.filter((p) => sameEntity(p.sign, sign) && LIFT_STEP_CODES.indexOf(p.code) >= 0);
  return rows.find((p) => p.code === PROBLEM.LiftNoPower) ?? rows[0] ?? null;
}

/** What the first skier waits for when all is built, as far as the status line does not say it: the months to the season (n), or the snowmaking that
 *  misses in an open season without snow. `month` 0..11. */
export function skierWait(l: ResortLive | null, month: number, misses: "pump" | "guns" | null): { kind: "season" | "pump" | "guns"; n: number } | null {
  if (!l || !todaySummer(l)) return null;
  if (closedSeasonLine(l, false) === "snow") return misses ? { kind: misses, n: 0 } : null;
  const open = seasonOpenMonth(l), n = open < 0 ? 0 : (open - month + 12) % 12;
  return n > 0 ? { kind: "season", n } : null;
}

// ---- the month and the season -------------------------------------------------------------------

/** The largest cost of the month so far, null while nothing was paid. */
export function largestCost(l: ResortLive, city: CityStats): { id: NetRowId; value: number } | null {
  let best: { id: NetRowId; value: number } | null = null;
  for (const r of netRows(l)) if (r.sign < 0 && netRowShown(r.id, l, city) && r.value > 0 && (!best || r.value > best.value)) best = { id: r.id, value: r.value };
  return best;
}

/** The area is closed for its off-season. A warm week in the open season closes every trail too, but it is no off-season. */
export function offSeasonNow(l: ResortLive | null): boolean {
  return todaySummer(l) && closedSeasonLine(l, false) !== "snow";
}

/** What keeps the attraction where it is, the largest cause first. */
export type ScoreWhy = "noLodge" | "closed" | "efficiency" | "trails" | "all";
export function scoreWhy(row: ResortRow, l: ResortLive | null, summer: boolean): ScoreWhy | null {
  if (!l || l.attraction < 0) return null;
  if (row.lodges <= 0) return "noLodge";
  if (summer || (l.runsOpen === 0 && row.runs > 0)) return "closed";
  if (l.efficiencyPct >= 0 && l.efficiencyPct < 95 && l.attractionFull > l.attraction) return "efficiency";
  if (l.runsOpen >= 0 && trailsBySnow(l).open < trailsOf(row)) return "trails";
  return trailsOf(row) > 0 ? "all" : null;
}

/** The twelve chart months from season month 0 on: is each a ski month? Null while the dates are not known or no month is closed. */
export function skiMonthsOf(l: Pick<ResortLive, "seasonOpen" | "seasonClose"> | null, firstMonth0: number): boolean[] | null {
  if (!l || !(l.seasonOpen >= 0) || !(l.seasonClose >= 0)) return null;
  const out: boolean[] = [];
  for (let i = 0; i < 12; i++) out.push(inSeason((firstMonth0 + i) % 12, l.seasonOpen, l.seasonClose));
  return out.every((x) => x) ? null : out;
}
