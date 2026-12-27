/*
 * src/hub/NewsView.tsx - the page behind "News" on the Overview: the hints that are put aside, with the way back, and what happened in the city's
 * ski areas, one fold per ski season. The newest season and every one with a new entry are open, the hints only while there is no news. A row opens
 * the page or the place it is about, and a record's row has an x (every other kind would be told again or is a fact to keep). An entry is over: what is wrong now stands on the Overview. The entries are saved (C# SkiNewsSystem); names, guests and money come from the hub's own rows, so they equal the pages.
 * Panel file (gate R11): subscribes news$, resorts$, selectedResort$, lifts$, runs$, history$, hiddenHints$, records$.
 */
import { useEffect, useLayoutEffect, useMemo } from "react";
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { LocalizedEntityName, Unit } from "cs2/l10n";
import type { Entity } from "cs2/utils";
import { NEWS, hiddenHints$, history$, hubTriggers, lifts$, news$, records$, resorts$, runs$, sameEntity, selectedResort$ } from "../bindings";
import type { HistoryArea, LiftRow, NewsRow, RecordRow, ResortRow, RunRow } from "../bindings";
import { useT } from "../l10n";
import type { Translate } from "../l10n";
import { BackRow } from "./AttractionView";
import { BUILD_ITEM_ICON } from "./buildItems";
import { Fold } from "./fit";
import { lastKeyOf, lengthOf, monthOfKey, seasonOf, seasonTotals, sumAreas, yearOfKey } from "./historyRules";
import { folds$, historyToday$, isFoldOpen, openFold, seasonPick$, toggleFold, view$ } from "./hubState";
import type { HubView } from "./hubState";
import { HUB_FMT, HUB_LOC, monthShortName } from "./hubText";
import { newsFold, newsSeasons, withFreshFolds } from "./newsRules";
import { lookLayout } from "./overviewRules";
import type { LookRow } from "./overviewRules";
import { AssetIcon, Glyph, InfoLine, LocText, PagePart, SignedNum, Tip, cx, numArg, useUnits } from "./parts";
import { recordName, recordValue } from "./Records";
import { ofAvalanches, recordOfNews, skierOfNews } from "./recordRules";
import { STAR_GLYPH } from "./ResortStars";
import { SeasonName } from "./SeasonLink";
import { HintRow } from "./WorthALook";
import type { LookContext } from "./WorthALook";
import styles from "./hub.module.scss";

interface City { areas: readonly ResortRow[]; lifts: readonly LiftRow[]; runs: readonly RunRow[]; history: readonly HistoryArea[]; records: readonly RecordRow[]; selected: Entity; inches: boolean; t: Translate }

/** Opens a page for a ski area of the news. */
function openFor(c: City, sign: Entity, view: HubView): void {
  if (!sameEntity(sign, c.selected)) hubTriggers.selectResort(sign);
  view$.update(view);
}

interface Parts { icon: JSX.Element; title: JSX.Element | string; detail?: JSX.Element; worth?: JSX.Element; open?: () => void }

function newsParts(n: NewsRow, c: City): Parts {
  const { t } = c, here = c.areas.some((a) => sameEntity(a.sign, n.sign));
  const warn = (bad: boolean): JSX.Element => <Glyph src="Media/Glyphs/Warning.svg" className={cx(styles.lookIcon, bad ? styles.glyphBadTone : styles.glyphWarnTone)} />;
  const lift = c.lifts.find((x) => sameEntity(x.entity, n.subject)), trail = c.runs.find((x) => sameEntity(x.entity, n.subject));
  const count = numArg(n.count, Unit.Integer);
  const seasonPage = here ? () => { seasonPick$.update(n.key); openFor(c, n.sign, "season"); } : undefined;
  const toLift = lift ? () => hubTriggers.focusLift(lift.entity, lift.top) : undefined, liftName = lift ? lift.name : t(HUB_LOC.todaySomeLift);
  switch (n.kind) {
    case NEWS.SeasonResult: {
      const sum = seasonTotals(c.history.find((h) => h && sameEntity(h.sign, n.sign)) ?? null, n.key);
      return {
        icon: <AssetIcon src="Media/Game/Icons/Calendar.svg" className={styles.lookIcon} />, open: seasonPage,
        title: sum ? <LocText entry={HUB_FMT.newsResult} args={{ N: numArg(sum.now.guests, Unit.Integer) }} /> : t(HUB_LOC.seasonTotals),
        worth: sum ? <SignedNum value={Math.round(sum.now.net)} unit={Unit.Money} /> : undefined,
      };
    }
    case NEWS.Star:
      return {
        icon: <Glyph src={STAR_GLYPH} className={cx(styles.lookIcon, styles.starMarkOn)} />, title: <LocText entry={HUB_FMT.newsStar} args={{ N: numArg(n.key, Unit.Integer) }} />,
        open: here ? () => openFor(c, n.sign, "overview") : undefined,
      };
    case NEWS.Goals: {
      const running = c.history.some((h) => lengthOf(h) > 0 && seasonOf(lastKeyOf(h)) === n.key);
      return {
        icon: <Glyph src={STAR_GLYPH} className={cx(styles.lookIcon, styles.starMarkOn)} />, title: <LocText entry={HUB_FMT.newsGoals} args={{ N: count, GOAL: numArg(n.total, Unit.Integer) }} />,
        open: running && here ? () => { if (!isFoldOpen(folds$.value, "overview", "goals")) toggleFold("overview", "goals"); openFor(c, n.sign, "overview"); } : seasonPage,
      };
    }
    case NEWS.FirstRide:
      return { icon: <AssetIcon src={BUILD_ITEM_ICON.lift} className={styles.lookIcon} />, title: <LocText entry={HUB_FMT.newsFirstRide} args={{ NAME: lift ? lift.name : t(HUB_LOC.newsSomeLift) }} />, open: toLift };
    case NEWS.Avalanche: {
      const name = trail ? trail.name : t(HUB_LOC.newsSomeTrail);
      return {
        icon: warn(n.count > 0), open: trail ? () => hubTriggers.focusRun(trail.entity) : undefined,
        title: n.count > 1 ? <LocText entry={HUB_FMT.todayEventAvalancheHurt} args={{ NAME: name, N: count }} />
          : n.count === 1 ? <LocText entry={HUB_FMT.todayEventAvalancheHurtOne} args={{ NAME: name }} /> : <LocText entry={HUB_FMT.todayEventAvalanche} args={{ NAME: name }} />,
      };
    }
    case NEWS.Danger:
      return {
        icon: warn(false), open: seasonPage,
        // On a single day the most trails are all the trails, so the title has the number and there is no second line
        title: n.count > 1 ? <LocText entry={HUB_FMT.newsDanger} args={{ N: count }} />
          : n.total > 1 ? <LocText entry={HUB_FMT.newsDangerOne} args={{ N: numArg(n.total, Unit.Integer) }} /> : t(HUB_LOC.newsDangerTrail),
        detail: n.count > 1 ? <LocText entry={HUB_FMT.newsDangerMost} args={{ N: numArg(n.total, Unit.Integer) }} /> : undefined,
      };
    case NEWS.NoPower:
      return {
        icon: <AssetIcon src={BUILD_ITEM_ICON.lift} className={styles.lookIcon} />, open: toLift,
        title: n.count > 1 ? <LocText entry={HUB_FMT.newsPower} args={{ NAME: liftName, N: count }} /> : <LocText entry={HUB_FMT.newsPowerOne} args={{ NAME: liftName }} />,
        detail: n.total > 1 ? <LocText entry={HUB_FMT.newsPowerMonths} args={{ N: numArg(n.total, Unit.Integer) }} /> : undefined,
      };
    case NEWS.Record: {
      const r = recordOfNews(n), at = lift ? lift.name : trail ? trail.name : "", skier = skierOfNews(n, c.records);
      return {
        icon: ofAvalanches(r.kind) ? warn(false) : <AssetIcon src="Media/Game/Icons/Trophy.svg" className={styles.lookIcon} />, title: <LocText entry={HUB_FMT.newsRecord} args={{ NAME: recordName(r.kind, t) }} />,
        detail: skier ? <LocalizedEntityName value={skier} /> : at !== "" ? <>{at}</> : undefined, worth: recordValue(r.kind, r.value, c.inches, t),
        open: here ? () => { if (!isFoldOpen(folds$.value, "history", "records")) toggleFold("history", "records"); historyToday$.update(false); openFor(c, n.sign, "history"); } : undefined,
      };
    }
    case NEWS.BuildingsNeeded:
      return {
        icon: <AssetIcon src={BUILD_ITEM_ICON.groomingShed} className={styles.lookIcon} />, open: () => view$.update("buildings"),
        title: <LocText entry={HUB_FMT.newsBuildings} args={{ MONTH: monthShortName(monthOfKey(n.key), t), YEAR: String(yearOfKey(n.key)) }} />,
      };
    default:
      return { icon: warn(false), title: <LocText entry={HUB_FMT.newsLost} args={{ N: count }} /> };
  }
}

function NewsLine({ n, c }: { n: NewsRow; c: City }): JSX.Element {
  const { icon, title, detail, worth, open } = newsParts(n, c);
  const signs = c.areas.filter((a) => a.kind === 0);   // without the Not linked row, which is always there
  const area = signs.length > 1 ? signs.find((a) => sameEntity(a.sign, n.sign)) : undefined;   // with one ski area its name says nothing
  const inner = (
    <>
      {icon}
      <div className={styles.lookText}>
        <div className={styles.lookTitle}>{title}</div>
        {area && <div className={styles.lookDetail}>{area.name}</div>}
        {detail && <div className={styles.lookDetail}>{detail}</div>}
      </div>
      {worth && <div className={styles.lookWorth}><div className={styles.lookValue}>{worth}</div></div>}
      <div className={styles.newsMonth}>{monthShortName(monthOfKey(n.month), c.t)}</div>
      <div className={styles.lookGo}>{open && <Glyph src="Media/Glyphs/ThickStrokeArrowRight.svg" className={styles.lookGoGlyph} />}</div>
    </>
  );
  return (
    <div className={cx(styles.lookRow, n.fresh && styles.newsFresh)}>
      {open ? <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.lookMain }} onSelect={open}>{inner}</Button> : <div className={styles.lookMain}>{inner}</div>}
      {n.kind !== NEWS.Record ? <div className={styles.lookClose} /> : (
        <Tip tip={c.t(HUB_LOC.newsClose)}>
          <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.lookClose }} onSelect={() => hubTriggers.closeRecordNews(n.sign, n.key)}>
            <Glyph src="Media/Glyphs/Close.svg" className={styles.lookCloseGlyph} />
          </Button>
        </Tip>
      )}
    </div>
  );
}

/** `look`: the Overview's rows of the shown ski area, null while it has none (not linked, or its numbers are not known yet). */
export function NewsView({ look }: { look: { rows: { faults: readonly LookRow[]; hints: readonly LookRow[] }; c: LookContext } | null }): JSX.Element {
  const t = useT();
  const news = useValue(news$), history = useValue(history$), hints = useValue(hiddenHints$);
  const c: City = { areas: useValue(resorts$), lifts: useValue(lifts$), runs: useValue(runs$), history, records: useValue(records$), selected: useValue(selectedResort$), inches: useUnits().depthImperial, t };
  const all = useMemo(() => sumAreas(history), [history]);
  const own = look ? hints.find((x) => x && sameEntity(x.sign, look.c.sign)) ?? null : null;
  const aside = look ? lookLayout(look.rows, own, () => false).hidden : [];
  const seasons = newsSeasons(news, c.areas);
  const fresh = withFreshFolds("", seasons);
  useEffect(() => hubTriggers.newsSeen(), []);
  useLayoutEffect(() => {
    const open = openFold(folds$.value, "news"), next = withFreshFolds(open, seasons);
    if (next !== open) folds$.update({ ...folds$.value, news: next });
  }, [fresh]);   // not again when the player closes one
  return (
    <>
      <PagePart name={t(HUB_LOC.newsTitle)} />
      <BackRow t={t} />
      {look && aside.length > 0 && (
        // open only without news: a click on "News: 3 new" must show them on the first screen at every text size
        <Fold view="news" id={seasons.length > 0 ? "aside" : "asideOnly"} header label={t(HUB_LOC.newsAside)} value={numArg(aside.length, Unit.Integer)}>
          {aside.map((r) => <HintRow key={r.id} r={r} c={look.c} area={own} />)}
        </Fold>
      )}
      <InfoLine header label={t(HUB_LOC.newsTitle)} value={c.areas.filter((a) => a.kind === 0).length > 1 ? t(HUB_LOC.areaAll) : undefined} />
      {seasons.length === 0 && <div className={styles.lookNone}>{t(HUB_LOC.newsNone)}</div>}
      {seasons.map((s, i) => {
        const sum = seasonTotals(all, s.season);
        return (
          <Fold key={s.season} view="news" id={newsFold(s.season, i === 0)} label={<SeasonName season={s.season} />} value={sum ? (
            <>
              <div className={styles.newsGuests}><LocText entry={HUB_FMT.cardGuests} args={{ N: numArg(sum.now.guests, Unit.Integer) }} /></div>
              <SignedNum value={Math.round(sum.now.net)} unit={Unit.Money} />
            </>
          ) : undefined}>
            {s.rows.map((n, k) => <NewsLine key={`${n.kind} ${n.key} ${n.sign.index} ${n.month} ${k}`} n={n} c={c} />)}
          </Fold>
        );
      })}
    </>
  );
}
