/*
 * src/hub/SkierFolds.tsx - the Guests view's two skier folds: "Skiers today" (this area, the day ledger `skiDay`) and "City residents
 * who ski" (the whole city, `residentSkiers`). In the closed season (hubRules.todaySummer) neither shows: only a tram runs, its riders are
 * sightseers, so one row says the tram rides today (the ledger's rides) while there are any.
 * The missing-level slot keeps its height when empty, so nothing moves when the line comes or goes.
 * Words: a skier's ability is a level (Beginner, Intermediate, Advanced, Expert), never a tier or a rating. Skiers include snowboarders.
 * Panel file (gate R11): subscribes skiDay$, residentSkiers$ (WinterFolds only), gradeScheme$. The resident scan job runs only while
 * residentSkiers is observed, so it runs only while the Guests view shows the winter folds.
 * Engine notes: EngineNotes/SkierFolds.tsx.md
 */
import { useValue } from "cs2/api";
import { Unit } from "cs2/l10n";
import { GRADE_SCHEME, gradeScheme$, residentSkiers$, skiDay$ } from "../bindings";
import type { Entity } from "cs2/utils";
import type { ResidentSkiersState, ResortLive, SkiDayArea } from "../bindings";
import type { Translate } from "../l10n";
import { levelParts, skiDayOf, skierMissingLevel, todaySummer } from "./hubRules";
import { HUB_FMT, HUB_LOC, SKIER_LEVEL } from "./hubText";
import { IconText, MissingLine } from "./iconText";
import { BandMarker, FlexBar, InfoLine, LocText, PagePart, Tip, TipLines, cx, numArg } from "./parts";
import { Fold } from "./fit";
import styles from "./hub.module.scss";

/** The level bar's segment class per level: the rating color of the level's trails (North American, or European by class). */
const LEVEL_SEGMENT = ["segGreen", "segBlue", "segBlack", "segDoubleBlack"] as const;
const LEVEL_SEGMENT_EU = ["segGreen", "segRed", "segBlack", "segRoute"] as const;

/** The missing line's part for a level: the trail of that level's rating mark (band = level + 1). One <IconText> per entry (rule R-icon). */
function MissingPart({ level }: { level: number }): JSX.Element {
  switch (level) {
    case 0: return <IconText entry={HUB_LOC.skiersMissingGreen} line />;
    case 1: return <IconText entry={HUB_LOC.skiersMissingBlue} line />;
    case 2: return <IconText entry={HUB_LOC.skiersMissingBlack} line />;
    default: return <IconText entry={HUB_LOC.skiersMissingDblack} line />;
  }
}

function count(v: number | undefined): JSX.Element | string {
  return numArg(typeof v === "number" ? v : -1, Unit.Integer);
}

/** Fold A: "Skiers today" of the shown ski area. */
function SkiersToday({ a, l, t }: { a: SkiDayArea | null; l: ResortLive | null; t: Translate }): JSX.Element {
  const eu = useValue(gradeScheme$) === GRADE_SCHEME.European;
  const segments: readonly string[] = eu ? LEVEL_SEGMENT_EU : LEVEL_SEGMENT;
  const parts = levelParts(a ? a.levels : null);
  const names = SKIER_LEVEL.map((e) => t(e));
  const sinceLoad = !!a && a.sinceLoad && t(HUB_LOC.skiersNoteSinceLoad);
  const missing = skierMissingLevel(a, todaySummer(l));
  const missingN = a && missing >= 0 ? a.noLevel[missing] : -1;
  return (
    <Fold view="guests" id="skiers" header label={t(HUB_LOC.guestsGroupSkiers)}
      mark={a && a.skiersCapped ? "≈" : undefined}
      value={count(a ? a.skiers : -1)}
      tip={<TipLines lines={[t(HUB_LOC.skiersTipHeader), t(HUB_LOC.skiersTipGuests), sinceLoad]} />}>
      <FlexBar
        className={cx(styles.diffBar, styles.levelBar)}
        tip={<TipLines lines={[...names.map((n, i) => ({ label: n, value: count(a ? parts[i] : -1) })), sinceLoad]} />}
        parts={parts.map((n, i) => ({ grow: n, className: cx(styles.diffSeg, styles[segments[i]]) }))}
      />
      <div className={styles.levelLegend}>
        {names.map((n, i) => (
          <Tip key={i} tip={n}>
            <div className={styles.levelCell}>
              <BandMarker band={i + 1} />
              <div className={cx(styles.levelCount, parts[i] === 0 && styles.levelCountZero)}>{count(a ? parts[i] : -1)}</div>
            </div>
          </Tip>
        ))}
      </div>
      <InfoLine label={t(HUB_LOC.skiersRowBoarders)} value={count(a ? a.boarders : -1)}
        tip={<TipLines lines={[t(HUB_LOC.skiersTipBoarders), sinceLoad]} />} />
      <InfoLine label={t(HUB_LOC.guestsRowResidents)} value={count(a ? a.residents : -1)}
        tip={<TipLines lines={[t(HUB_LOC.skiersTipResidents), sinceLoad]} />} />
      <InfoLine label={t(HUB_LOC.guestsRowTourists)} value={count(a ? a.tourists : -1)}
        tip={<TipLines lines={[t(HUB_LOC.skiersTipTourists), sinceLoad]} />} />
      {/* The missing line's slot: always one row high, so the line coming or going moves nothing below it. */}
      {missing >= 0 ? (
        <Tip tip={<LocText entry={HUB_FMT.skiersMissingTip} args={{ N: count(missingN), LEVEL: names[missing] }} />}>
          <div className={styles.skierMissing}>
            <MissingLine head={HUB_LOC.skiersMissingHead} parts={[<MissingPart key="m" level={missing} />]} />
          </div>
        </Tip>
      ) : <div className={styles.skierMissing} />}
    </Fold>
  );
}

/** The resident state before the first scan (or a missing binding): every value "–". */
const NO_RESIDENTS: ResidentSkiersState = {
  known: false, seasonKnown: false, rows: -1, onSkis: -1, skiedThisSeason: -1, lessonThisSeason: -1, movedUp: -1, grewUp: -1, advancedPlus: -1, localAdvanced: -1,
};

/** Fold B: "Residents on skis", the whole city. */
function ResidentsOnSkis({ r: r0, t }: { r: ResidentSkiersState | null | undefined; t: Translate }): JSX.Element {
  const r: ResidentSkiersState = r0 ?? NO_RESIDENTS;
  const known = !!r && r.known;
  const season = known && r.seasonKnown;
  const of = (v: number, ok: boolean): JSX.Element | string => count(ok ? v : -1);
  const advanced = known && r.advancedPlus >= 0
    && <LocText key="a" entry={HUB_FMT.skiersAdvancedPlus} args={{ N: count(r.advancedPlus) }} />;
  return (
    <Fold view="guests" id="residentSkiers" header label={t(HUB_LOC.guestsGroupResidentSkiers)} value={of(r.onSkis, known)}
      tip={<TipLines lines={[t(HUB_LOC.skiersTipResidentHeader), advanced]} />}>
      <InfoLine label={t(HUB_LOC.skiersRowSeasonSkied)} value={of(r.skiedThisSeason, season)} tip={t(HUB_LOC.skiersTipSeasonSkied)} />
      <InfoLine label={t(HUB_LOC.skiersRowSeasonLessons)} value={of(r.lessonThisSeason, season)}
        tip={<TipLines lines={[t(HUB_LOC.skiersTipSeasonLessons), season && r.lessonThisSeason === 0 && t(HUB_LOC.skiersTipNoSchool)]} />} />
      <InfoLine label={t(HUB_LOC.skiersRowMovedUp)} value={of(r.movedUp, known)} tip={<TipLines lines={[t(HUB_LOC.skiersTipMovedUp), advanced]} />} />
      <InfoLine label={t(HUB_LOC.skiersRowLocal)} value={of(r.grewUp, known)}
        tip={<TipLines lines={[t(HUB_LOC.skiersTipLocal),
          known && r.localAdvanced >= 0 && <LocText key="l" entry={HUB_FMT.skiersAdvancedPlus} args={{ N: count(r.localAdvanced) }} />]} />} />
    </Fold>
  );
}

/** Both winter folds with their page parts (a component of its own: residentSkiers is observed only while they show). */
function WinterFolds({ a, l, t }: { a: SkiDayArea | null; l: ResortLive | null; t: Translate }): JSX.Element {
  const residents = useValue(residentSkiers$);
  return (
    <>
      <PagePart name={t(HUB_LOC.pageGuestsSkiers)} />
      <SkiersToday a={a} l={l} t={t} />
      <PagePart name={t(HUB_LOC.pageGuestsResidentSkiers)} />
      <ResidentsOnSkis r={residents} t={t} />
    </>
  );
}

/** The skier folds, flat rows in the view (the pager pages them). `sign` = the shown ski area (never Not linked). In the closed season the
 *  tram rides today replace them (nothing without a ride): "Skiers today 7" and "Residents on skis 83" stood on a July page. */
export function SkierFolds({ sign, l, t }: { sign: Entity; l: ResortLive | null; t: Translate }): JSX.Element {
  const day = useValue(skiDay$);
  const a = skiDayOf(day, sign);
  if (!todaySummer(l)) return <WinterFolds a={a} l={l} t={t} />;
  return a && a.rides > 0
    ? <InfoLine header label={t(HUB_LOC.guestsGroupTramRides)} value={count(a.rides)} tip={t(HUB_LOC.tramRidesTip)} />
    : <></>;
}

