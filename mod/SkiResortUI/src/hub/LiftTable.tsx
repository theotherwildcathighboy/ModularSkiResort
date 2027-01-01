/*
 * src/hub/LiftTable.tsx - one lift of the Lifts view: a two-line row (LiftLine2).
 * Line 1 holds the status word in a StableWidth of the LIFT_STATUS words, so the name never moves. Line 2 is ONE inert nowrap text node.
 * LiftRow.powered (the raw LiftPower) and `counted` (LiftServedRule.IsPowered) arrive from C#; the UI decides nothing.
 * While renaming, the fly part is a plain div (an <input> is never inside a <button>).
 * LiftLine2 memoizes on every prop and every LiftRow field (hubRules.sameFields).
 * The fly part and the pen pass focusKey={FOCUS_DISABLED} (rule R15): the hub is mouse-only and never takes the game's key focus.
 * Engine notes: EngineNotes/LiftTable.tsx.md
 */
import { memo } from "react";
import { Unit } from "cs2/l10n";
import { LocalizedFraction } from "../cs2shim";
import { LIFT_FEED, LIFT_STATE, LIFT_STATUS } from "../bindings";
import type { LiftRow, ProblemRow, ResortRow } from "../bindings";
import type { LocEntry, Translate } from "../l10n";
import { LIFT_WHY_WORDS, areaCapacityShown, capacityInRiders, liftClock, liftClosedLine, liftCostFullClosed, liftCostReason, liftKey, liftLine2Shown, liftRowClosing, liftRowMark, liftRowShown, liftWhyIndex, runsInSummer, sameFields } from "./hubRules";
import type { LiftCostReason } from "./hubRules";
import { PIC_GLYPH } from "./hubIcons";
import { ProblemText as LiftFactText } from "./StatusBlock";
import { HUB_FMT, HUB_LOC, LIFT_ROW_DEBRIS, LIFT_ROW_STORM, LIFT_TYPE, liftStatusEntry } from "./hubText";
import { CardMark } from "./CardRow";
import { clockText } from "./trailMapRules";
import { Glyph, HalfDot, InfoLine, LocText, Num, RowShell, StableWidth, TipLines, cx, numArg, speedArg, useTwelveHour, useUnits } from "./parts";
import type { TipLine } from "./parts";
import { RenameField } from "./RenameField";
import styles from "./hub.module.scss";

/** Tolerance of the alignment aid: within it the stations count as straight */
export const ALIGN_TOLERANCE_M = 0.5;
export const ALIGN_TOLERANCE_DEG = 0.5;

/** Row identity of a lift: (entity, top), the key focusLift sends */
export function liftId(row: LiftRow): string {
  return liftKey(row.entity, row.top);
}

/** The uphill capacity of an area: the lifts that take riders. One line for the Overview's Mountain facts and the Lifts view, so both say the same number. The
 *  rated sum of every complete lift is a row of its tooltip. */
export function CapacityLine({ row, lifts, summer, t, more }: {
  row: ResortRow | null | undefined; lifts: readonly LiftRow[]; summer: boolean; t: Translate; more?: TipLine;
}): JSX.Element {
  const capacity = areaCapacityShown(row ? row.capacityPerHour : null, lifts);
  const rated = row && Number.isFinite(row.ratedPerHour) && row.ratedPerHour >= 0 ? Math.round(row.ratedPerHour) : -1;
  const riders = capacityInRiders(lifts, summer);   // a summer total of trams only reads riders/h
  const allTrams = lifts.every((l) => !!l && l.type === "tram");   // the rated sum counts the chairlifts too: they carry skiers
  const value = (n: number, inRiders: boolean): JSX.Element | string => (n < 0 ? "–"
    : inRiders ? <LocText entry={HUB_FMT.capacityValueRiders} args={{ CAP: numArg(n, Unit.Integer) }} />
      : <LocText entry={HUB_FMT.capacityValue} args={{ CAP: numArg(n, Unit.Integer) }} />);
  return (
    <InfoLine label={t(HUB_LOC.liftsTotalCapacity)} value={value(capacity, riders)}
      tip={<TipLines lines={[t(HUB_LOC.liftsTotalCapacityTip), { label: t(HUB_LOC.liftsRatedCapacity), value: value(rated, riders && allTrams) }, more]} />} />
  );
}

/** Why a closed lift takes nobody (hubRules.liftClosedLine), in the words of the picked lift's Close row (LIFT_WHY) */
function ClosedText({ status, why, opensAt, clock, areaOpen, season, t }: {
  status: number; why: number; opensAt: string | null; clock: boolean; areaOpen: boolean; season: boolean; t: Translate;
}): JSX.Element {
  const i = liftWhyIndex(why);
  switch (liftClosedLine(status, why, clock, areaOpen, season)) {
    case "control": return opensAt ? <LocText entry={HUB_FMT.liftClosedControlUntil} args={{ TIME: opensAt }} /> : <>{t(HUB_LOC.liftClosedControl)}</>;
    case "season": return <>{t(HUB_LOC.liftClosedSeason)}</>;
    case "noTrail": return <>{t(HUB_LOC.liftClosedNoTrail)}</>;
    case "player": return <>{t(HUB_LOC.liftClosedPlayer)}</>;
    case "power": return <>{t(HUB_LOC.liftClosedPower)}</>;
    case "ruin": return <>{t(HUB_LOC.liftClosedRuin)}</>;
    case "why": return <LocText entry={HUB_FMT.liftServiceWhy} args={{ WORD: t(HUB_LOC.liftServiceClosed), REASON: t(HUB_LOC[LIFT_WHY_WORDS[i]]) }} />;
    case "night": return <>{t(HUB_LOC.todayLiftsNight)}</>;
    case "reopens": return <>{t(HUB_LOC.liftClosedReopens)}</>;
    default: return <>{""}</>;
  }
}

/** Line 2 as ONE text node (one <LocText> per variant: gate R13). full: the open card, which says in a sentence why nobody rides */
export function Line2Text({ row, partner, feed, why, summer, opensAt, clock, areaOpen, season, full, t }: {
  row: LiftRow; partner: boolean; feed: number; why: number; summer: boolean; opensAt: string | null; clock: boolean; areaOpen: boolean; season: boolean; full?: boolean; t: Translate;
}): JSX.Element {
  // a closed or unpowered row says why; a tram open in summer carries sightseers
  const v = liftLine2Shown(row, partner, feed, why, summer);
  if (v === "state") return <ClosedText status={row.status} why={why} opensAt={opensAt} clock={clock} areaOpen={areaOpen} season={season} t={t} />;
  if (v === "sightseeing") return <LocText entry={HUB_FMT.liftDetailSightseeing} args={{ CAP: numArg(row.capacityPerHour, Unit.Integer) }} />;
  if (v === "detail" || v === "detailOne" || v === "detailNone" || v === "noRidersWay" || v === "noRidersUnfed") {
    const CAP = row.capacityPerHour >= 0 ? numArg(row.capacityPerHour, Unit.Integer) : "–";
    if (v === "detailOne") return <LocText entry={HUB_FMT.liftDetailOne} args={{ CAP }} />;
    if (v === "detailNone") return <LocText entry={HUB_FMT.liftDetailNone} args={{ CAP }} />;
    // A lift without riders keeps its capacity on the row (the total below is the sum of the rows); the why is its tooltip's
    // and the band's (problem tone)
    if (full && v === "noRidersWay") return <>{t(HUB_LOC.liftNoRidersWay)}</>;
    if (full && v === "noRidersUnfed") return <>{t(HUB_LOC.liftNoRidersUnfed)}</>;
    if (v === "noRidersWay" || v === "noRidersUnfed") return <LocText entry={HUB_FMT.liftDetailNoRiders} args={{ CAP }} />;
    return <LocText entry={HUB_FMT.liftDetail} args={{ CAP, N: numArg(row.runsServed, Unit.Integer) }} />;
  }
  switch (v) {
    case "sectionMissing": return <>{t(HUB_LOC.liftLine2SectionMissing)}</>;
    case "stationsPair": return <>{t(HUB_LOC.liftLine2StationsPair)}</>;
    case "stationsBaseOnly": return <>{t(HUB_LOC.liftLine2StationsBaseOnly)}</>;
    case "stationsTopOnly": return <>{t(HUB_LOC.liftLine2StationsTopOnly)}</>;
    default: return <>{t(HUB_LOC.liftLine2Unfinished)}</>;
  }
}

/** The tooltip line of a reduced bill (hubRules.liftCostReason picks the reason). Null = billed in full */
function liftCostReducedEntry(reason: LiftCostReason): LocEntry | null {
  switch (reason) {
    case "noPower": return HUB_LOC.liftCostReducedNoPower;
    case "destroyed": return HUB_LOC.liftCostReducedDestroyed;
    case "sectionMissing": return HUB_LOC.liftCostReducedSectionMissing;
    case "unfinished": return HUB_LOC.liftCostReducedUnfinished;
    case "closedByYou": return HUB_LOC.liftCostReducedClosed;
    case "noOpenRun": return HUB_LOC.liftCostReducedNoOpenRun;
    default: return null;
  }
}

/** The type word of a row (LIFT_TYPE[row.type]). It is null for an unknown or missing type */
export function liftTypeWord(row: LiftRow, t: Translate): string | null {
  const e = row && typeof row.type === "string" ? LIFT_TYPE[row.type] : undefined;
  return e ? t(e) : null;
}

/** "Open until" while it takes riders ("Last ride 19:00" at 11:39 read as past); "Last ride" once closed today, as the boards. */
export function ClockText({ kind, time }: { kind: string; time: string }): JSX.Element {
  return kind === "opens" ? <LocText entry={HUB_FMT.liftOpens} args={{ TIME: time }} />
    : kind === "closes" ? <LocText entry={HUB_FMT.liftRunsUntil} args={{ TIME: time }} /> : <LocText entry={HUB_FMT.liftLastRide} args={{ TIME: time }} />;
}

/** The technical figures of a lift, for its tooltip and the fold of its card. */
export function liftFigures(row: LiftRow, t: Translate, imperial: boolean, summer: boolean, fullClosed: boolean, twelve: boolean): TipLine[] {
  const straight = row.alignKnown &&
    Math.abs(row.alignOffsetM) <= ALIGN_TOLERANCE_M && Math.abs(row.alignYawDeg) <= ALIGN_TOLERANCE_DEG;
  const complete = row.state === LIFT_STATE.Running || row.state === LIFT_STATE.Static;
  const reduced = liftCostReducedEntry(liftCostReason(row));
  // Per-type numbers go through placeholders. 0 (unknown) reads "–"
  const SPEED = speedArg(row.speedMps, imperial);   // m/s or ft/min (Options > Lengths and elevation)
  const SEATS = row.seats > 0 ? numArg(row.seats, Unit.Integer) : "–";
  return [
        row.type === "tram" && t(HUB_LOC.liftTramStorm),
        row.type === "tbar" && t(HUB_LOC.liftTBarStorm),
        { label: t(HUB_LOC.liftLength), value: row.lengthM >= 0 ? <Num value={row.lengthM} unit={Unit.Length} /> : "–" },
        { label: t(HUB_LOC.liftRise), value: <Num value={row.riseM} unit={Unit.Height} signed /> },
        {
          label: t(HUB_LOC.liftRide),
          value: row.rideTimeS >= 0
            ? <LocText entry={HUB_FMT.liftRideMin} args={{ MIN: numArg(row.rideTimeS / 60, Unit.FloatSingleFraction) }} /> : "–",
        },
        <LocText key="rt" entry={HUB_FMT.liftRideTip} args={{ SPEED }} />,
        // "Capacity  2,400 skiers/h", the unit the row's line 2 uses
        {
          label: t(HUB_LOC.liftCapacity),
          value: row.capacityPerHour >= 0
            ? (summer && runsInSummer(row) ? <LocText entry={HUB_FMT.capacityValueRiders} args={{ CAP: numArg(row.capacityPerHour, Unit.Integer) }} /> : <LocText entry={HUB_FMT.capacityValue} args={{ CAP: numArg(row.capacityPerHour, Unit.Integer) }} />) : "–",   // riders in summer, as the row says
        },
        <LocText key="ct" entry={HUB_FMT.liftCapacityTip} args={{ SEATS, SPEED }} />,
        { label: t(HUB_LOC.liftRuns), value: <Num value={row.runsServed} unit={Unit.Integer} /> },
        { label: t(HUB_LOC.liftCost), value: row.costMonth >= 0 ? <Num value={row.costMonth} unit={Unit.MoneyPerMonth} /> : "–" },
        reduced ? t(reduced) : fullClosed && t(HUB_LOC.liftCostFullClosed),
        { label: t(HUB_LOC.liftSections), value: <Num value={row.sections} unit={Unit.Integer} /> },
        { label: t(HUB_LOC.liftTowers), value: <Num value={row.towers} unit={Unit.Integer} /> },
        {
          label: t(HUB_LOC.liftChairs),
          value: complete
            ? <LocalizedFraction value={Math.max(0, row.chairsRiding | 0)} total={Math.max(0, row.chairs | 0)} unit={Unit.Integer} />
            : <Num value={row.chairs} unit={Unit.Integer} />,
        },
        straight && t(HUB_LOC.liftStraight),
        row.alignKnown && !straight && { label: t(HUB_LOC.alignOffset), value: <Num value={row.alignOffsetM} unit={Unit.Length} signed /> },
        row.alignKnown && !straight && { label: t(HUB_LOC.alignAngle), value: <Num value={row.alignYawDeg} unit={Unit.Angle} signed /> },
        row.towersRemoved > 0 && t(HUB_LOC.liftTowerRemoved),
        row.lastRideMin >= 0 && <LocText key="lr" entry={HUB_FMT.liftLastRideTip} args={{ TIME: clockText(row.lastRideMin, twelve) ?? "–" }} />,
        t(HUB_LOC.liftSignTip),
  ];
}

/** The name, the status word and line 2 are on the row itself. The type word shows there only when the area mixes types. */
function liftTip(row: LiftRow, feed: number, t: Translate, facts: readonly ProblemRow[] | undefined, figures: readonly TipLine[]): JSX.Element {
  return (
    <TipLines
      lines={[
        liftTypeWord(row, t),
        // the row's second line says why in full words; the tooltip repeats it where the line is cut short
        feed === LIFT_FEED.NoWayIn && t(HUB_LOC.liftNoRidersWay),
        feed === LIFT_FEED.OnlyFromUnfed && t(HUB_LOC.liftNoRidersUnfed),
        // The line's geometry facts (a low span, a sharp bend, a tower past its wheels) live on the lift, not in the band
        ...(facts ?? []).map((p, i) => <LiftFactText key={`f${i}`} p={p} t={t} />),
        ...figures,
      ]}
    />
  );
}

/** What the area and the rider counts say about one lift. */
export interface LiftInfo {
  /** A lone station of the other kind is placed in this area (hubRules.partnerPlaced) */
  partner: boolean;
  /** LiftRiderCount.closedWhy of the row's base station (LIFT_CLOSED_WHY, 0 = takes riders): a Running row reads closed */
  why: number;
  /** LiftRiderCount.opensMin of the row's base station: when avalanche control lets it open (-1 = none or unknown) */
  opensMin: number;
  /** LiftRiderCount.feed of the row's base station (LIFT_FEED, 0 = unknown): a lift that gets no riders says why on line 2 */
  feed: number;
  /** LiftRiderCount.service of the row's base station (LIFT_SERVICE, 0 = open): a closed lift still carrying riders reads Closing */
  service: number;
  /** The shown area is closed for the summer (hubRules.todaySummer): a tram open then reads "sightseeing" */
  summer: boolean;
  /** The area had lift rides in today's ski day (hubRules.rodeToday): a lift closed for the night then reads "Last ride", else "Opens" */
  rodeToday: boolean;
  /** The area is outside its lift hours (not out of the season): a lift held by "no open trail" then reads the night clock too */
  areaNight: boolean;
  /** hubRules.seasonDone of the area: only a tram names the hour it opens, the others say off-season */
  seasonDone: boolean;
  /** A trail of the area counts open (ResortLive.summer off) */
  areaOpen: boolean;
  /** ResortLive.unlitOpenMin: when a lift with unlit trails only opens (-1 = not today) */
  unlitOpenMin: number;
  /** The lift's geometry facts (hubRules.liftFactsOf), lines of its tooltip; undefined = none */
  facts: readonly ProblemRow[] | undefined;
}

export interface LiftLineProps extends LiftInfo {
  row: LiftRow;
  t: Translate;
  /** The status words, translated, Storm and Debris included (the word cell's StableWidth blinds) */
  words: readonly string[];
  /** The lift-type words, translated (the type cell's StableWidth blinds), while the shown area's rows span two or more
   *  types. A null value means no type cell (a one-type area keeps the plain row) */
  typeWords: readonly string[] | null;
  /** the people in the lift's line while it runs and the line is long (LiftsView: hubRules.liftLineRowShown), else 0 */
  lineN: number;
  /** Picked: its card under the row has the second line's facts. */
  focused: boolean;
  renaming: boolean;
  onPick: (row: LiftRow) => void;
  onPen: (row: LiftRow) => void;
  onRename: (row: LiftRow, text: string) => void;
  onRenameClose: () => void;
}

function LiftLine2Impl({ row, partner, t, words, why, opensMin, feed, service, typeWords, summer, rodeToday, areaNight, seasonDone, areaOpen, unlitOpenMin, lineN, facts, focused, renaming, onPick, onPen, onRename, onRenameClose }: LiftLineProps): JSX.Element {
  // "Open until HH:MM" while it takes riders, "Last ride" after it closed today, "Opens" before the first chair (hubRules.liftClock)
  const clock = liftClock(row, why, rodeToday, areaNight, unlitOpenMin, seasonDone);
  const twelve = useTwelveHour();   // a hook: called on every render
  const clockTime = clock ? clockText(clock.min, twelve) : null;
  const noRiders = feed === LIFT_FEED.NoWayIn || feed === LIFT_FEED.OnlyFromUnfed;
  const imperial = useUnits().lengthImperial;   // a hook: called on every render, not only while the tip shows (React #300)
  // a Running lift that takes no riders now reads Closed (Storm, Debris): hubRules.liftRowShown
  const shown = liftRowShown(row.status, why);
  const status = shown.status;
  const mark = liftRowMark(status, feed);   // a running lift without riders carries the caution dot its line 2 has
  const markCls = mark.ring
    ? cx(styles.liftDot, styles.liftDotRing, mark.tone === "warn" ? styles.liftRingWarn : styles.liftRingDim)
    : cx(styles.liftDot, mark.tone === "dim" ? styles.liftDotDim : styles.liftDotNormal);
  // A filled caution dot (no power) is the half-filled dot (icon scheme): shape and color, never color alone.
  const halfDot = !mark.ring && mark.tone === "warn";
  const closing = liftRowClosing(shown, service);   // the Close row's word while riders still ride
  const wordTone = closing || status === LIFT_STATUS.NoPower || status === LIFT_STATUS.Destroyed || status === LIFT_STATUS.SectionMissing ? styles.liftWordWarn
    : status === LIFT_STATUS.ChairsStopped || status === LIFT_STATUS.Unfinished || status === LIFT_STATUS.Closed ? styles.liftWordDim : null;
  const warns = (noRiders && status === LIFT_STATUS.Running) || status === LIFT_STATUS.NoPower || status === LIFT_STATUS.Destroyed || status === LIFT_STATUS.SectionMissing;
  const inner = (
    <>
      <CardMark open={focused} />
      {halfDot ? <HalfDot /> : <div className={markCls} />}
      <div className={cx(styles.rowName, !renaming && styles.liftPlateCell)}>
        {renaming ? (
          <RenameField key="rename" initial={row.name} onCommit={(text) => onRename(row, text)} onClose={onRenameClose} />
        ) : <div className={styles.liftPlate}>{row.name}</div>}
      </div>
      {typeWords && (
        <StableWidth samples={typeWords} align="end" className={styles.liftTypeWord}>
          {liftTypeWord(row, t) ?? ""}
        </StableWidth>
      )}
      <StableWidth samples={words} align="end" className={cx(styles.liftWord, wordTone)}>
        {t(closing ? HUB_LOC.liftServiceClosing : shown.word === "storm" ? LIFT_ROW_STORM : shown.word === "debris" ? LIFT_ROW_DEBRIS : liftStatusEntry(status))}
      </StableWidth>
    </>
  );
  return (
    <div className={cx(styles.liftRow2, focused && styles.runRowFocused)}>
      <div className={styles.liftLine1}>
        <RowShell renaming={renaming} flyClass={styles.liftFly} tip={renaming ? null : liftTip(row, feed, t, facts, liftFigures(row, t, imperial, summer, liftCostFullClosed(row, why, service, areaNight), twelve))} onPick={() => onPick(row)}
          penLines={[t(HUB_LOC.rename), t(HUB_LOC.liftNameTip), t(HUB_LOC.renameTip)]} onPen={() => onPen(row)}>
          {inner}
        </RowShell>
      </div>
      {!focused && <div className={styles.liftLine2}>
        {warns && <Glyph src={PIC_GLYPH.warning} className={cx(styles.liftLine2Warn, styles.glyphWarnTone)} />}
        <div className={cx(styles.liftLine2Main, warns && styles.liftWordWarn)}><Line2Text row={row} partner={partner} feed={feed} why={why} summer={summer}
          opensAt={clockText(opensMin, twelve)} clock={!!clockTime} areaOpen={areaOpen} season={seasonDone} t={t} /></div>
        {lineN > 0 && (
          <div className={styles.liftLastRide}><LocText entry={HUB_FMT.liftLineRow} args={{ N: numArg(lineN, Unit.Integer) }} /></div>
        )}
        {clock && clockTime && (
          <div className={styles.liftLastRide}>
            <ClockText kind={clock.kind} time={clockTime} />
          </div>
        )}
      </div>}
    </div>
  );
}

/** Re-render a row only when a prop or a field of its row changed (hubRules.sameFields) */
export const LiftLine2 = memo(LiftLine2Impl, (a, b) => sameFields(a, b, ["row"]));
