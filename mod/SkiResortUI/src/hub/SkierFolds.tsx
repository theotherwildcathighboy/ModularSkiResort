/*
 * src/hub/SkierFolds.tsx - the Guests view's skiers: the ones of today by level (this area, the day ledger `skiDay`) and the fold "Residents who ski"
 * (the whole city, `residentSkiers`). In the closed season (hubRules.todaySummer) neither shows: only a tram runs, its riders are
 * sightseers, so one row says the tram rides today (the ledger's rides) while there are any.
 * Words: a skier's ability is a level (Beginner, Intermediate, Advanced, Expert), never a tier or a rating. Skiers include snowboarders.
 * Panel file (gate R11): subscribes skiDay$, residentSkiers$ (WinterFolds only). The resident scan job runs only while
 * residentSkiers is observed, so it runs only while the Guests view shows the winter folds.
 * Engine notes: EngineNotes/SkierFolds.tsx.md
 */
import { useValue } from "cs2/api";
import { Unit } from "cs2/l10n";
import { residentSkiers$, skiDay$ } from "../bindings";
import type { Entity } from "cs2/utils";
import type { ResidentSkiersState, ResortLive } from "../bindings";
import type { Translate } from "../l10n";
import { levelParts, skiDayOf, skierMissingLevel, todaySummer } from "./hubRules";
import { HUB_FMT, HUB_LOC, SKIER_LEVEL } from "./hubText";
import { IconText, MissingLine } from "./iconText";
import { IconLine, Meter, MeterFill, Problem } from "./cardParts";
import { PIC_GLYPH } from "./hubIcons";
import { BandMarker, InfoLine, LocText, PagePart, StableWidth, TipLines, numArg } from "./parts";
import { Fold } from "./fit";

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

/** The skiers of today: how many, a bar for each level, and the level that finds no trail of its own. A level without a skier has no bar. */
export function SkiersNow({ sign, l, t }: { sign: Entity; l: ResortLive | null; t: Translate }): JSX.Element {
  const a = skiDayOf(useValue(skiDay$), sign);
  if (todaySummer(l)) return <></>;
  const parts = levelParts(a ? a.levels : null), most = Math.max(1, ...parts), names = SKIER_LEVEL.map((e) => t(e));
  const sinceLoad = !!a && a.sinceLoad && t(HUB_LOC.skiersNoteSinceLoad);
  const missing = skierMissingLevel(a, false);
  const widest = parts.map(count);   // the four bars start and end at the same place
  return (
    <>
      <PagePart name={t(HUB_LOC.pageGuestsSkiers)} />
      <IconLine glyph={[PIC_GLYPH.skier]} label={t(HUB_LOC.guestsGroupSkiers)} value={<>{a && a.skiersCapped && <div>≈</div>}<div>{count(a ? a.skiers : -1)}</div></>}
        tip={<TipLines lines={[t(HUB_LOC.skiersTipHeader), t(HUB_LOC.skiersTipGuests), sinceLoad]} />} />
      {parts.map((n, i) => n > 0 && (
        <Meter key={i} glyph={<BandMarker band={i + 1} />} value={<StableWidth samples={widest} align="end">{count(n)}</StableWidth>} tip={<TipLines lines={[{ label: names[i], value: count(n) }, sinceLoad]} />}>
          <MeterFill share={n / most} />
        </Meter>
      ))}
      {missing >= 0 && a && (
        <Problem tip={<LocText entry={HUB_FMT.skiersMissingTip} args={{ N: count(a.noLevel[missing]), LEVEL: names[missing] }} />}>
          <MissingLine head={HUB_LOC.skiersMissingHead} parts={[<MissingPart key="m" level={missing} />]} />
        </Problem>
      )}
    </>
  );
}

/** Who skis today, as rows of the fold "Tourists and residents". */
export function SkierRows({ sign, l, t }: { sign: Entity; l: ResortLive | null; t: Translate }): JSX.Element {
  const a = skiDayOf(useValue(skiDay$), sign), sinceLoad = !!a && a.sinceLoad && t(HUB_LOC.skiersNoteSinceLoad);
  if (todaySummer(l)) return <></>;
  return (
    <>
      <InfoLine label={t(HUB_LOC.skiersRowTourists)} value={count(a ? a.tourists : -1)} tip={<TipLines lines={[t(HUB_LOC.skiersTipTourists), sinceLoad]} />} />
      <InfoLine label={t(HUB_LOC.skiersRowResidents)} value={count(a ? a.residents : -1)} tip={<TipLines lines={[t(HUB_LOC.skiersTipResidents), sinceLoad]} />} />
      <InfoLine label={t(HUB_LOC.skiersRowBoarders)} value={count(a ? a.boarders : -1)} tip={<TipLines lines={[t(HUB_LOC.skiersTipBoarders), sinceLoad]} />} />
    </>
  );
}

/** The resident state before/** The resident state before the first scan (or a missing binding): every value "–". */
const NO_RESIDENTS: ResidentSkiersState = {
  known: false, seasonKnown: false, rows: -1, onSkis: -1, skiedThisSeason: -1, lessonThisSeason: -1, movedUp: -1, grewUp: -1, advancedPlus: -1, localAdvanced: -1,
};

/** "Residents who ski", the whole city. */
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

/** The city's residents who ski (a component of its own: residentSkiers is observed only while it shows). Nothing in the closed season. */
export function WinterFolds({ l, t }: { l: ResortLive | null; t: Translate }): JSX.Element {
  return todaySummer(l) ? <></> : <ResidentsPart t={t} />;
}

function ResidentsPart({ t }: { t: Translate }): JSX.Element {
  const residents = useValue(residentSkiers$);
  return (
    <>
      <PagePart name={t(HUB_LOC.pageGuestsResidentSkiers)} />
      <ResidentsOnSkis r={residents} t={t} />
    </>
  );
}

/** The closed season's one row: the tram rides of today. Nothing without a ride. */
export function TramRides({ sign, l, t }: { sign: Entity; l: ResortLive | null; t: Translate }): JSX.Element {
  const a = skiDayOf(useValue(skiDay$), sign);
  return todaySummer(l) && a && a.rides > 0 ? <InfoLine header label={t(HUB_LOC.guestsGroupTramRides)} value={count(a.rides)} tip={t(HUB_LOC.tramRidesTip)} /> : <></>;
}
