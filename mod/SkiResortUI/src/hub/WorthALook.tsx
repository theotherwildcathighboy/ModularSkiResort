/*
 * src/hub/WorthALook.tsx - the Overview's one list of faults and hints: what is wrong or idle and what that costs (overviewRules.lookRows).
 * A row opens the page or the place it is about. A fault has no x: it stays until it is repaired. A hint has one: C# puts it aside until the
 * next ski season, trails closed for avalanches for today only, and it shows again when it counts more (overviewRules.putAside). The row keeps
 * its place with Undo until the page closes. The News page (NewsView.tsx) brings it back later: its link stands in the heading, with the number of
 * new entries. The fold "more" belongs to the view "overview".
 * An avalanche morning and the large blasts stand above the list (MorningRow.tsx, LoadRow.tsx).
 * Panel file (gate R11): subscribes hiddenHints$, news$, resorts$, folds$. The rows come from OverviewPage.tsx.
 */
import { useRef, useState } from "react";
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import { SEASON_FINDING, hiddenHints$, hubTriggers, news$, resorts$, sameEntity } from "../bindings";
import type { AvalancheMorning, LiftRow, ProblemRow, ResortLive, ResortRow, SnowLoad } from "../bindings";
import type { LocEntry, Translate } from "../l10n";
import { GLYPH_FOLD_CLOSED, GLYPH_FOLD_OPEN } from "./fit";
import { DANGER_WORDS, dangerShown, problemVariant } from "./hubRules";
import type { ProblemVariant } from "./hubRules";
import { BUILD_ITEM_ICON } from "./buildItems";
import { folds$, historyBack$, historyToday$, isFoldOpen, openServices, seasonCard$, seasonPick$, toggleFold, view$ } from "./hubState";
import { monthOfKey, yearOfKey } from "./historyRules";
import { HUB_FMT, HUB_LOC, monthShortName } from "./hubText";
import { freshNews, knownNews } from "./newsRules";
import { LoadRow, LoadsRow } from "./LoadRow";
import { MorningAway, MorningRow } from "./MorningRow";
import { forToday, hintCount, lookLayout, putAside } from "./overviewRules";
import type { LookRow, LookWorth, PutAside } from "./overviewRules";
import { AssetIcon, Glyph, GoMark, InfoLine, LocText, PagePart, SignedNum, Tip, cx, numArg } from "./parts";
import { FINDING_ICON, findingFact, findingLever } from "./SeasonView";
import { BandText, ProblemIconEl, ProblemText, bandClick, bandTip, runClick } from "./StatusBlock";
import styles from "./hub.module.scss";

/** What a problem costs, in one short sentence. A problem that is not here has none: its name says it all. */
const COST_TEXT: Readonly<Partial<Record<ProblemVariant, LocEntry>>> = {
  noLodge: HUB_LOC.lookNoLodge,
  lodgesAllOff: HUB_LOC.problemTipLodgesAllOff,
  lodgesSomeOff: HUB_LOC.problemTipLodgesAllOff,
  efficiency: HUB_LOC.lookEfficiency,
  efficiencyMore: HUB_LOC.lookEfficiency,
  notRunning: HUB_LOC.lookEfficiency,
  notRunningMore: HUB_LOC.lookEfficiency,
  liftNoPower: HUB_LOC.lookStops,
  liftSectionMissing: HUB_LOC.lookPoints,
  liftUnfinished: HUB_LOC.lookPoints,
  mixedLiftTypes: HUB_LOC.lookPoints,
  stationsPair: HUB_LOC.lookPoints,
  stationsBaseOnly: HUB_LOC.lookPoints,
  stationsTopOnly: HUB_LOC.lookPoints,
  liftChairsStopped: HUB_LOC.lookChairs,
  liftNoRidersWay: HUB_LOC.lookRiders,
  liftNoRidersUnfed: HUB_LOC.lookRiders,
  liftLongLine: HUB_LOC.lookLine,
  liftOut: HUB_LOC.lookRiders,
  liftRuin: HUB_LOC.problemTipLiftRuin,
  skiingOffForNow: HUB_LOC.lookSkiingOff,
  skiingOff: HUB_LOC.lookSkiingOff,
  trailsOffForNow: HUB_LOC.lookTrailsOff,
  trailsOff: HUB_LOC.lookTrailsOff,
  runsUnrateable: HUB_LOC.lookFewPoints,
  runsFlat: HUB_LOC.lookFlat,
  freeLodges: HUB_LOC.lookFlat,
  schoolsNotLinked: HUB_LOC.lookFlat,
  signNoRoad: HUB_LOC.lookSignRoad,
  lodgeNoRoad: HUB_LOC.lookNoRoad,
  skiDaysCannotReach: HUB_LOC.lookLate,
  skiDaysOutOfTime: HUB_LOC.lookLate,
  skiDaysNoGuestsNear: HUB_LOC.lookFar,
  noParkingNearLodge: HUB_LOC.lookParking,
  lodgeNotSlopeside: HUB_LOC.lookReach,
  summitLodgeNotLiftServed: HUB_LOC.lookSummit,
  schoolNoGreenRun: HUB_LOC.lookSchool,
  trailLooseEnd: HUB_LOC.lookLooseEnd,
  depotNoRoad: HUB_LOC.lookDepotRoad,
  busLodgeNoRoad: HUB_LOC.lookBusRoad,
  busNoWay: HUB_LOC.lookBusRoad,
  busTooLong: HUB_LOC.lookBusLong,
  busTraffic: HUB_LOC.lookBusTraffic,
  busTrafficStuck: HUB_LOC.lookBusTraffic,
  busTrafficAllStuck: HUB_LOC.lookBusTraffic,
  hazardClosed: HUB_LOC.problemTipHazardClosed,
  hazardDebris: HUB_LOC.problemTipHazardDebris,
};

function costText(p: ProblemRow, t: Translate): JSX.Element | string | null {
  const v = problemVariant(p);
  if (v === "runsUnserved" || v === "noLift") return p.pct >= 0 ? <LocText entry={HUB_FMT.lookUnserved} args={{ PCT: numArg(p.pct, Unit.Percentage) }} /> : null;
  const e = v ? COST_TEXT[v] : undefined;
  return e ? t(e) : null;
}

function WorthCell({ worth, t }: { worth: LookWorth; t: Translate }): JSX.Element {
  const unit = worth.kind === "attraction" ? HUB_LOC.ovUnitScore : worth.kind === "month" ? HUB_LOC.ovUnitMonth
    : worth.kind === "season" ? HUB_LOC.ovUnitSeason : HUB_LOC.ovUnitGuests;
  const u = worth.kind === "attraction" ? Unit.Integer : worth.kind === "guests" ? Unit.Percentage : Unit.Money;
  return (
    <div className={styles.lookWorth}>
      <div className={styles.lookValue}><SignedNum value={worth.value} unit={u} /></div>
      <div className={styles.lookUnit}>{t(unit)}</div>
    </div>
  );
}

interface RowParts { icon: JSX.Element; title: JSX.Element | string; detail: JSX.Element | string | null; tip: JSX.Element | null; open: (() => void) | null; map?: boolean }

export interface LookContext { live: ResortLive | null; lifts: readonly LiftRow[]; factors: readonly ProblemRow[]; sign: ResortRow["sign"]; t: Translate }

function rowParts(r: LookRow, c: LookContext): RowParts {
  const { t, live } = c;
  switch (r.kind) {
    case "problem": {
      const p = r.band.row, click = bandClick(r.band);
      return {
        icon: <ProblemIconEl p={p} className={styles.lookIcon} />, title: <BandText b={r.band} t={t} />, detail: costText(p, t), tip: bandTip(r.band, c.factors, live, t),
        open: click ? () => runClick(click, p) : null, map: click === "lift" || click === "sign",
      };
    }
    case "finding":
      return {
        icon: <AssetIcon src={FINDING_ICON[r.finding.kind] ?? FINDING_ICON[SEASON_FINDING.EndEarlier]} className={styles.lookIcon} />,
        title: findingFact(r.finding, c.lifts, t), detail: findingLever(r.finding, t), tip: null,
        open: () => { seasonPick$.update(-1); view$.update("season"); },
      };
    case "card":
      return {
        icon: <AssetIcon src="Media/Game/Icons/Calendar.svg" className={styles.lookIcon} />,
        title: t(r.running ? HUB_LOC.cardLast : HUB_LOC.cardOver), detail: <LocText entry={HUB_FMT.cardHint} args={{ N: numArg(r.guests, Unit.Integer) }} />, tip: null,
        open: () => { seasonPick$.update(r.season); seasonCard$.update(r.season); view$.update("season"); },
      };
    case "grooming":
      return {
        icon: <AssetIcon src={BUILD_ITEM_ICON.groomingShed} className={styles.lookIcon} />,
        title: t(HUB_LOC.opsGuestLoss),
        detail: r.missed > 0 ? <LocText entry={HUB_FMT.lookGrooming} args={{ N: numArg(r.missed, Unit.Integer) }} /> : null, tip: <>{t(HUB_LOC.opsGuestLossTip)}</>, open: openServices,
      };
    case "danger": {
      const n = dangerShown(live);
      return {
        icon: <Glyph src="Media/Glyphs/Warning.svg" className={cx(styles.lookIcon, styles.glyphWarnTone)} />,
        title: <LocText entry={HUB_FMT.lookDangerWord} args={{ WORD: n >= 0 ? t(HUB_LOC[DANGER_WORDS[n]]) : "–" }} />,
        detail: t(HUB_LOC.lookDanger), tip: null, open: () => { historyBack$.update("overview"); historyToday$.update(true); view$.update("history"); },
      };
    }
    case "bare": {
      const n = r.loads.length, first = r.loads[0];
      return {
        icon: <Glyph src="Media/Glyphs/Warning.svg" className={cx(styles.lookIcon, styles.glyphWarnTone)} />,
        title: t(HUB_LOC.loadBareTitle),
        detail: n === 1 ? <LocText entry={HUB_FMT.loadBareOne} args={{ TRAIL: first.name }} /> : <LocText entry={HUB_FMT.loadBareMany} args={{ N: numArg(n, Unit.Integer) }} />,
        tip: null, open: n === 1 ? () => hubTriggers.focusRun(first.trail) : () => view$.update("runs"),
      };
    }
    default:
      return {
        icon: <ProblemIconEl p={r.problem} className={styles.lookIcon} />,
        title: <ProblemText p={r.problem} t={t} />, detail: <LocText entry={HUB_FMT.lookOtherArea} args={{ AREA: r.area.name }} />, tip: null, open: () => hubTriggers.selectResort(r.area.sign),
      };
  }
}

function AsideText({ r, a, t }: { r: LookRow; a: PutAside; t: Translate }): JSX.Element {
  if (a.until < 0) return <>{t(HUB_LOC.ovHiddenToday)}</>;
  const args = { MONTH: monthShortName(monthOfKey(a.until), t), YEAR: String(yearOfKey(a.until)) };
  return hintCount(r) >= 0 ? <LocText entry={HUB_FMT.ovUntilMore} args={args} /> : <LocText entry={HUB_FMT.ovUntil} args={args} />;
}

/** `aside`: the row is put aside. It says until when and has the button that brings it back, as Undo with `fresh` (its height at the click). */
function Row({ r, c, aside, fresh, onHide }: { r: LookRow; c: LookContext; aside: PutAside | null; fresh: string | null; onHide: (id: string, height: string) => void }): JSX.Element {
  const box = useRef<HTMLDivElement>(null);
  const { icon, title, detail, tip, open, map } = rowParts(r, c), hidden = aside !== null;
  const inner = (
    <>
      {icon}
      <div className={styles.lookText}>
        <div className={styles.lookTitle}>{title}</div>
        {aside ? <div className={styles.lookDetail}><AsideText r={r} a={aside} t={c.t} /></div> : detail !== null && <div className={styles.lookDetail}>{detail}</div>}
      </div>
      {!hidden && r.worth && <WorthCell worth={r.worth} t={c.t} />}
      {!hidden && <GoMark open={open !== null} map={!!map} />}
    </>
  );
  return (
    <div ref={box} style={hidden && fresh !== null ? { minHeight: fresh } : undefined} className={cx(styles.lookRow, r.fault && styles.lookFault, r.kind === "card" && styles.lookGold, hidden && styles.lookHidden)}>
      <Tip tip={tip}>
        {open && !hidden
          ? <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.lookMain }} onSelect={open}>{inner}</Button>
          : <div className={styles.lookMain}>{inner}</div>}
      </Tip>
      {hidden ? (
        <Button focusKey={FOCUS_DISABLED} variant="flat" className={cx(styles.segButton, styles.lookBring)} onSelect={() => hubTriggers.showHint(c.sign, r.id)}>
          {c.t(fresh !== null ? HUB_LOC.trailUndo : HUB_LOC.ovBring)}
        </Button>
      ) : r.fault ? <div className={styles.lookClose} /> : (
        <Tip tip={c.t(forToday(r) ? HUB_LOC.ovHideToday : HUB_LOC.ovHide)}>
          <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.lookClose }} onSelect={() => {
            onHide(r.id, `${box.current ? box.current.offsetHeight : 0}px`);
            hubTriggers.hideHint(c.sign, r.id, hintCount(r));
          }}>
            <Glyph src="Media/Glyphs/Close.svg" className={styles.lookCloseGlyph} />
          </Button>
        </Tip>
      )}
    </div>
  );
}

/** A hint on the News page, with Show. */
export function HintRow({ r, c, area }: { r: LookRow; c: LookContext; area: Parameters<typeof putAside>[1] }): JSX.Element {
  return <Row r={r} c={c} aside={putAside(r, area)} fresh={null} onHide={() => undefined} />;
}

/** `hut`: a patrol hut can be placed now. */
export interface LookMornings { own: AvalancheMorning | null; away: ReadonlyArray<{ m: AvalancheMorning; area: ResortRow }>; hut: boolean; loads: { own: readonly SnowLoad[]; many: readonly SnowLoad[]; away: ReadonlyArray<{ l: SnowLoad; n: number; area: ResortRow }> } }

/** The heading with the link to the News page. `hidden`: hints that are put aside, null = there is no list, so without news no heading. */
export function LookHead({ hidden, t }: { hidden: number | null; t: Translate }): JSX.Element | null {
  const news = useValue(news$), areas = useValue(resorts$), unread = freshNews(news, areas), any = knownNews(news, areas).length > 0;
  if (hidden === null && !any) return null;
  return (
    <>
      <PagePart name={t(HUB_LOC.ovLook)} />
      <InfoLine header label={t(HUB_LOC.ovLook)} value={!hidden && !any ? undefined : (
        <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.headLink }} onSelect={() => view$.update("news")}>
          <div>{unread > 0 ? <LocText entry={HUB_FMT.newsNew} args={{ N: numArg(unread, Unit.Integer) }} /> : t(HUB_LOC.newsTitle)}</div>
          <Glyph src="Media/Glyphs/ThickStrokeArrowRight.svg" className={styles.headLinkGlyph} />
        </Button>
      )} />
    </>
  );
}

export function WorthALook({ rows, morning, c }: { rows: { faults: readonly LookRow[]; hints: readonly LookRow[] }; morning: LookMornings; c: LookContext }): JSX.Element {
  const folds = useValue(folds$);
  const area = useValue(hiddenHints$).find((x) => x && sameEntity(x.sign, c.sign)) ?? null;
  const [fresh, setFresh] = useState<Readonly<Record<string, string>>>({});
  const key = (id: string): string => `${c.sign.index} ${id}`;
  const { top, more, hidden } = lookLayout(rows, area, (id) => fresh[key(id)] !== undefined);
  const row = (r: LookRow): JSX.Element => <Row key={r.id} r={r} c={c} aside={putAside(r, area)} fresh={fresh[key(r.id)] ?? null}
    onHide={(id, height) => setFresh({ ...fresh, [key(id)]: height })} />;
  const moreOpen = isFoldOpen(folds, "overview", "more");
  const { t } = c;
  return (
    <>
      <LookHead hidden={hidden.length} t={t} />
      {morning.own && <MorningRow m={morning.own} hut={morning.hut} t={t} />}
      {morning.away.map((x) => <MorningAway key={`${x.area.sign.index}`} m={x.m} area={x.area} t={t} />)}
      {morning.loads.many.length > 0 && <LoadsRow of={morning.loads.many} t={t} />}
      {morning.loads.own.map((l) => <LoadRow key={`l${l.trail.index}`} l={l} t={t} />)}
      {morning.loads.away.map((x) => <MorningAway key={`l${x.area.sign.index}`} m={null} head={x.n > 1 ? <LocText entry={HUB_FMT.loadMany} args={{ N: numArg(x.n, Unit.Integer) }} /> : <LocText entry={HUB_FMT.loadTitle} args={{ TRAIL: x.l.name }} />} area={x.area} t={t} />)}
      {top.length === 0 && !morning.own && morning.away.length + morning.loads.many.length + morning.loads.own.length + morning.loads.away.length === 0 && (
        <div className={styles.lookNone}>
          <Glyph src="Media/Glyphs/Checkmark.svg" className={styles.lookNoneGlyph} />
          <div>{t(HUB_LOC.problemNone)}</div>
        </div>
      )}
      {top.map(row)}
      {more.length > 0 && (
        <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.infoLine, styles.foldRow, moreOpen && styles.foldRowOpen) }} onSelect={() => toggleFold("overview", "more")}>
          <Glyph src={moreOpen ? GLYPH_FOLD_OPEN : GLYPH_FOLD_CLOSED} className={styles.foldMark} />
          <div className={styles.infoLabel}><LocText entry={HUB_FMT.ovMore} args={{ N: numArg(more.length, Unit.Integer) }} /></div>
        </Button>
      )}
      {moreOpen && more.map(row)}
    </>
  );
}
