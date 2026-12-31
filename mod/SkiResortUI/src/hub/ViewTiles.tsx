/*
 * src/hub/ViewTiles.tsx - the view tiles: they are the navigation. One cs2/ui Button per HUB_TILES entry; a click sets the local view$.
 * A value change never changes a tile's size. The Money tile is wider (a six-digit signed sum fits at every text scale), with its "≈"
 * in a fixed trailing slot. Six tiles: History is the header's button (HubHeader.tsx), because seven tiles cut captions at text scale
 * 1.25 (test-hub-layout.js checks that every caption and value shows whole).
 * Not linked: Runs and Lifts show totals, and Buildings shows the count of buildings in no area.
 * Panel file (hub gate). It subscribes resorts$, selectedResort$, resortLive$, convert$, city$ (the month's name in the Guests tooltip), the local
 * view$, lifts$ and liftRiders$ (the Lifts tip's "Open without riders", hubRules.liftsOpenNoRiders) and buildings$ (the Buildings tile's
 * open-of-all count, buildingRules.buildingsTile; "–" before the first building rows), news$ (the number on the Overview tile).
 */
import type { RefObject } from "react";
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import { LocalizedFraction } from "../cs2shim";
import { NULL_ENTITY, STAR_PART, buildings$, city$, convert$, liftRiders$, lifts$, resortLive$, resortStars$, news$, resorts$, selectedResort$ } from "../bindings";
import type { ResortLive, ResortRow, ResortStarsArea } from "../bindings";
import { buildingsOf, buildingsTileShown } from "./buildingRules";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import { areaShut, buildingsAndWages, convertWaiting, liftsOpenNoRiders, liftsPoweredTip, liftsTile, liveOf, moneyShort, runsTile, seasonOpenMonth, tilesOffSeason, trailsBySnow, trailsOf, trailsOpenNow, unfinishedLifts } from "./hubRules";
import { HUB_TILES, view$ } from "./hubState";
import type { HubView } from "./hubState";
import { HUB_FMT, HUB_LOC, monthName } from "./hubText";
import { freshNews } from "./newsRules";
import { monthKnown } from "./overviewRules";
import { LocText, ShortMoney, Tip, TipLines, cx, numArg } from "./parts";
import { currentResort, resortEntries } from "./resortData";
import { starTips } from "./StarLine";
import { starsOf } from "./starRules";
import styles from "./hub.module.scss";

const CAPTION: Readonly<Record<HubView, LocEntry>> = {
  overview: HUB_LOC.tileOverview,
  runs: HUB_LOC.tileRuns,
  lifts: HUB_LOC.tileLifts,
  buildings: HUB_LOC.tileBuildings,
  guests: HUB_LOC.tileGuests,
  money: HUB_LOC.tileMoney,
  history: HUB_LOC.tileHistory,   // no tile
  season: HUB_LOC.tileHistory,    // no tile
  attraction: HUB_LOC.tileOverview,   // no tile
  news: HUB_LOC.tileOverview,   // no tile
};

const DASH = <span>{"–"}</span>;

/** The tile's caption: "Runs open" on a sign's Runs tile, else CAPTION. */
function captionOf(v: HubView, unlinked: boolean): LocEntry {
  return v === "runs" && !unlinked ? HUB_LOC.tileRunsOpen : CAPTION[v];
}

function numArgEl(n: number): JSX.Element {
  const a = numArg(n, Unit.Integer);
  return typeof a === "string" ? <span>{a}</span> : a;
}

/** The Buildings tile's numbers (buildingRules.buildingsTile) of the shown area, or of no area; null before the first rows. */
type BuildingsTile = NonNullable<ReturnType<typeof buildingsTileShown>>;

/** `off` = the area is closed for the season (hubRules.tilesOffSeason): plain totals. A lift that runs then (a tram) keeps the open count. */
function tileValue(v: HubView, row: ResortRow, l: ResortLive | null, unlinked: boolean, bt: BuildingsTile | null, off: boolean): JSX.Element {
  switch (v) {
    case "overview":
      // No number: the page behind it has all of them. A mountain in the text color
      return <svg className={styles.tileMountain} viewBox="0 0 18 16"><path d="M1 15L7 4L10 9L12 6L17 15Z" fill="#ffffff" /></svg>;
    case "runs": {
      if (unlinked) return numArgEl(trailsOf(row));
      // Open now / all; a trail that a hazard, the player's Close or the dark keeps shut is not open. While the area takes no
      // skier (summer, no lift running: hubRules.areaShut) none is open; the tip names the trails with snow to open
      const rt = runsTile(row, l);
      if (rt && off) return numArgEl(rt.total);
      return rt ? <LocalizedFraction value={trailsOpenNow(row, l)} total={rt.total} unit={Unit.Integer} /> : numArgEl(trailsOf(row));   // how many are open is not known yet
    }
    case "lifts": {
      if (unlinked) return numArgEl(row.liftRows);
      // Open / drawn: every line counts, unfinished ones included; a complete lift that takes no riders now is not open.
      const lt = liftsTile(row, l);
      if (lt && off && lt.open === 0) return numArgEl(lt.drawn);
      return lt ? <LocalizedFraction value={lt.open} total={lt.drawn} unit={Unit.Integer} /> : numArgEl(row.liftRows);
    }
    case "buildings":
      // open now / all (an open lodge whose seats are full is open); Not linked shows the count, like the Trails and Lifts tiles.
      // "–" before C#'s first building rows (buildingRules.buildingsTileShown): a false "0 / 0" stood there after a load
      if (!bt) return DASH;
      if (unlinked || off) return numArgEl(bt.total);
      return <LocalizedFraction value={bt.open} total={bt.total} unit={Unit.Integer} />;
    case "guests":
      return !unlinked && l && l.guestsThisMonth >= 0 ? numArgEl(l.guestsThisMonth) : DASH;
    default:
      return l && (unlinked || monthKnown(l)) ? <ShortMoney value={l.netMonth} signed /> : DASH;
  }
}

/** The Finances tile's tone: +1 a gain, -1 a loss, 0 none (another tile, unknown, or zero), as vanilla's budget colors its net. */
function moneyTone(v: HubView, l: ResortLive | null): number {
  if (v !== "money" || !monthKnown(l) || !Number.isFinite(l.netMonth)) return 0;
  return l.netMonth > 0 ? 1 : l.netMonth < 0 ? -1 : 0;
}

function tileMark(v: HubView, l: ResortLive | null, unlinked: boolean): "≈" | "" {
  if (!l || unlinked) return "";
  if (v === "runs" && l.snowEstimated) return "≈";
  if (v === "money" && l.netEstimated) return "≈";
  return "";
}

function tileTip(v: HubView, row: ResortRow, l: ResortLive | null, unlinked: boolean, month: number, t: Translate, noRiders: number,
  bt: BuildingsTile | null, off: boolean, stars: ResortStarsArea | null): JSX.Element {
  const opens = off && !unlinked ? seasonOpenMonth(l) : -1;
  const offSeason = opens >= 0 ? <LocText key="os" entry={HUB_FMT.tileTipOffSeason} args={{ MONTH: monthName(opens, t) }} /> : off && !unlinked && t(HUB_LOC.tileTipOffSeasonPlain);
  switch (v) {
    case "overview":
      return <TipLines lines={[l && l.attraction >= 0 && !l.attractionHeld && { label: t(HUB_LOC.tileAttraction), value: numArg(l.attraction, Unit.Integer) },
        t(HUB_LOC.tileTipAttraction),
        l && l.efficiencyPct >= 0 && <LocText key="s" entry={HUB_FMT.tileTipStaffing} args={{ PCT: numArg(l.efficiencyPct, Unit.Percentage) }} />,
        l && l.attractionFull >= 0 && <LocText key="f" entry={HUB_FMT.tileTipFull} args={{ N: numArg(l.attractionFull, Unit.Integer) }} />,
        l && l.attractionHeld && t(HUB_LOC.tileTipHeld)]} />;
    // The Not linked tiles show totals (the trails, row.liftRows). So their second line is UNLINKED_NOTE, not the
    // "fully open" / "counted of complete" meaning of a sign's tile.
    case "runs":
      return <TipLines lines={[unlinked ? t(HUB_LOC.unlinkedNote) : offSeason || t(HUB_LOC.tileTipRuns),
        !unlinked && l && trailsBySnow(l).partly > 0 && <LocText key="p" entry={HUB_FMT.tileTipPartly} args={{ N: numArg(trailsBySnow(l).partly, Unit.Integer) }} />,
        !unlinked && l && trailsBySnow(l).closed > 0 && <LocText key="c" entry={HUB_FMT.tileTipClosed} args={{ N: numArg(trailsBySnow(l).closed, Unit.Integer) }} />,
        !unlinked && areaShut(row, l) && (runsTile(row, l)?.open ?? 0) > 0 &&
          <LocText key="r" entry={HUB_FMT.tileTipReady} args={{ N: numArg(runsTile(row, l)?.open ?? 0, Unit.Integer) }} />,
        ...starTips(stars, STAR_PART.Trail)]} />;
    case "lifts": {
      // hubRules.unfinishedLifts is 0 unless the live row knows the complete count.
      const n = unlinked ? 0 : unfinishedLifts(row, l);
      const lt = unlinked ? null : liftsTile(row, l);
      // the power line yields to "Closed now" (liftsPoweredTip is null while a lift is closed).
      const powered = unlinked ? null : liftsPoweredTip(row, l);
      return <TipLines lines={[unlinked ? t(HUB_LOC.unlinkedNote) : (lt && lt.open === 0 && offSeason) || t(HUB_LOC.tileTipLifts),
        n > 0 && <LocText key="u" entry={HUB_FMT.tileTipUnfinished} args={{ N: numArg(n, Unit.Integer) }} />,
        // C# counts every complete lift that carries nobody now (closed, no power, chairs stopped): "6 / 6" never stands beside
        // "Lift 6: no power"
        !!lt && lt.closed > 0 && <LocText key="c" entry={HUB_FMT.tileTipLiftsOff} args={{ N: numArg(lt.closed, Unit.Integer) }} />,
        // an open lift no skier reaches stays open (it runs) and is named here, as the Today card and the band name it
        noRiders > 0 && <LocText key="r" entry={HUB_FMT.tileTipLiftsNoRiders} args={{ N: numArg(noRiders, Unit.Integer) }} />,
        powered !== null && <LocText key="p" entry={HUB_FMT.tileTipPowered} args={{ N: numArg(powered, Unit.Integer) }} />,
        ...starTips(stars, STAR_PART.Lift)]} />;
    }
    case "buildings":
      // the value already reads open / all; the rest is not one word (closed, deactivated, not counted), so the row words say it
      return offSeason && bt
        ? <TipLines lines={[offSeason, <LocText key="o" entry={HUB_FMT.tileTipOpen} args={{ N: numArg(bt.open, Unit.Integer) }} />]} />
        : <>{unlinked ? t(HUB_LOC.unlinkedNote) : t(HUB_LOC.tileTipBuildings)}</>;
    case "guests":
      // This month and the one before by name (city.month).
      return <TipLines lines={[<LocText key="g" entry={HUB_FMT.tileTipGuests} args={{ MONTH: monthName(month, t) }} />,
        l && l.thisMonthSinceLoad && t(HUB_LOC.tileTipSinceLoad),
        l && l.lastMonthFull && l.guestsLastMonth >= 0 && <LocText key="l" entry={HUB_FMT.tileTipLast} args={{
          MONTH: monthName(month, t, 1), N: numArg(l.guestsLastMonth, Unit.Integer),
        }} />]} />;
    default:
      // The tile is the Finances view's Net, this month so far. It shows "≈" only while a term is unknown (netEstimated).
      return <TipLines lines={[t(HUB_LOC.tileTipMoney),
        l && moneyShort(l.netMonth) && <LocText key="x" entry={HUB_FMT.tileTipMoneyExact} args={{ AMOUNT: numArg(l.netMonth, Unit.Money, true) }} />,
        l && l.thisMonthSinceLoad && t(HUB_LOC.tileTipSinceLoad),
        l && l.netEstimated && buildingsAndWages(l) >= 0 && t(HUB_LOC.tileTipEst),
        l && buildingsAndWages(l) < 0 && t(HUB_LOC.tileTipEstBuildings)]} />;
  }
}

export function ViewTiles({ tilesRef }: { tilesRef: RefObject<HTMLDivElement> }): JSX.Element {
  const t = useT();
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const live = useValue(resortLive$);
  const view = useValue(view$);
  const city = useValue(city$);
  const buildingRows = useValue(buildings$);
  const starRows = useValue(resortStars$);
  const allLifts = useValue(lifts$);
  const riders = useValue(liftRiders$);
  const unread = freshNews(useValue(news$), resorts);
  const waiting = convertWaiting(useValue(convert$));
  const cur = currentResort(resortEntries(resorts), selected);
  const row = cur.row;
  const unlinked = cur.isUnlinked;
  const l = row ? liveOf(live, unlinked ? null : row.sign) : null;
  const bt = buildingsTileShown(buildingRows, buildingsOf(buildingRows, row && !unlinked ? row.sign : NULL_ENTITY));
  const off = !unlinked && tilesOffSeason(l, waiting);
  const stars = starsOf(starRows, row && !unlinked ? row.sign : null);
  const ltNow = row && !unlinked ? liftsTile(row, l) : null;
  const noRiders = row && !unlinked && ltNow ? liftsOpenNoRiders(allLifts, riders, row.sign, ltNow.open) : 0;
  return (
    <div ref={tilesRef} className={styles.tileRow}>
      {HUB_TILES.map((v) => {
        // The attraction's page, the season, the history and the news are behind the Overview: its tile stays lit and leads back
        const on = v === view || (v === "overview" && (view === "attraction" || view === "season" || view === "history" || view === "news"));
        const mark = tileMark(v, l, unlinked);
        return (
          <Tip key={v} tip={row ? tileTip(v, row, l, unlinked, city.month, t, noRiders, bt, off, stars) : undefined}>
            <Button
              focusKey={FOCUS_DISABLED}
              theme={{ button: cx(styles.tile, on && styles.tileOn, v === "money" && styles.tileWide) }}
              selected={on}
              onSelect={() => { if (v !== view) view$.update(v); }}
            >
              <div className={cx(styles.tileValue, !on && moneyTone(v, l) > 0 && styles.tileValueGood, !on && moneyTone(v, l) < 0 && styles.tileValueBad)}>
                {row ? tileValue(v, row, l, unlinked, bt, off) : DASH}
              </div>
              {v === "money" ? (
                // The Money tile's "≈" sits in a fixed trailing slot of the caption (always reserved), because the absolute corner
                // mark overlapped the last digit at 130-150 % text. The slot is a fixed-width flex item in a flex row. It is not an
                // inline-block span, which is unproven in Gameface and would collapse when empty. That would shift the caption when
                // "≈" toggles.
                <div className={styles.tileCaptionRow}>
                  <div className={styles.tileCaption}>{t(captionOf(v, unlinked))}</div>
                  <div className={styles.tileCaptionMark}>{mark}</div>
                </div>
              ) : (
                <>
                  <div className={styles.tileCaption}>{t(captionOf(v, unlinked))}</div>
                  <div className={styles.tileMark}>{mark}</div>
                  {v === "overview" && !on && unread > 0 && <div className={styles.tileBadge}>{numArgEl(unread)}</div>}
                </>
              )}
            </Button>
          </Tip>
        );
      })}
    </div>
  );
}
