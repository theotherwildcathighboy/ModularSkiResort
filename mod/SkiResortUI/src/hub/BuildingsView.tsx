/*
 * src/hub/BuildingsView.tsx - the Buildings view: every building of the shown ski area (or of none, in the Not linked view), in C#'s order
 * (BuildingRow, buildings$); a long list in the families of the build menu (buildingRules.buildingSections).
 * A row is the building's card, its name and one state word (buildingRules.buildingWord) in a fixed-width cell; a click flies there.
 * A row with facts is a fold (folds$ "buildings", one id per building); the click that opens it also flies.
 * A grooming shed or pump house folds into its panel, a Ski Bus Stop and a lodge into their cards (BusStop.tsx, LodgeCard.tsx); under a pump house stands the button for trails without snow guns. Below the rows: the hotels within the walk of a lodge, the guest loss and the snowmaking order (Operations.tsx).
 * Panel file (gate R11): subscribes resorts$, selectedResort$, buildings$, hotels$, lodgeSeats$, lodgeParking$, operations$, busStops$, resortStars$ (no Demand: the joins are by
 * entity), runs$ and runLive$ (the trails of the snowmaking order).
 * Engine notes: EngineNotes/BuildingsView.tsx.md
 */
import { Fragment, useMemo } from "react";
import type { ReactNode } from "react";
import { useValue } from "cs2/api";
import { Unit } from "cs2/l10n";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import type { Entity } from "cs2/utils";
import { BUILDING_KIND, BUILDING_STATE, CANNON_IDLE, NULL_ENTITY, STAR_PART, buildings$, busStops$, entityId, hotels$, hubTriggers, lodgeParking$, lodgeSeats$, operations$, resortStars$, resorts$, runLive$, runs$, sameEntity, selectedResort$ } from "../bindings";
import type { BuildItemId, BuildingRow, BusStopRow, HotelRow, LodgeParkingRow, LodgeSeatRow, OperationsArea, OperationsState } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import { BUILDINGS_FOLDED_FROM, BUILDING_WORDS, buildingFold, buildingFoldId, buildingSections, buildingStateTip, buildingWord, buildingsOf, buildingsTile, byEntity, cannonIdle, guestLossShown, gunlessOffer, operationsAreaOf, snowOrderShown } from "./buildingRules";
import { BUILD_ITEM_ICON } from "./buildItems";
import { GlyphCard, hintEntry } from "./buildTiles";
import { CardMark } from "./CardRow";
import { Fold } from "./fit";
import { LUNCH_LINK_M, RULE_DIST_M, SLOPESIDE_M, runLiveMap, seatTipParts } from "./hubRules";
import { foldLast$, folds$, isFoldOpen, toggleFold } from "./hubState";
import { BUILDING_WORD, BUILD_FAMILY_NAME, BUILD_LABEL, HUB_FMT, HUB_LOC, LODGE_BUILDING, LODGE_TIER } from "./hubText";
import { LodgeCard } from "./LodgeCard";
import { GuestLossLine, GunlessLine, OperationsFold, SnowOrderFold } from "./Operations";
import { MERGE_STATE, MERGE_TIER_ITEM } from "./BuildingCard";
import { BusStopCard, BusWhyLine } from "./BusStop";
import { AssetIcon, Divider, InfoLine, LocText, Num, StableWidth, Tip, TipLines, cx, numArg, ofTotal } from "./parts";
import { currentResort, resortEntries } from "./resortData";
import { starGain, starsOf } from "./starRules";
import type { StarGain } from "./starRules";
import styles from "./hub.module.scss";

const VIEW = "buildings";
const DASH = "–";

/** The short word of an own school, patrol, bus stop, grooming shed, pump house or avalanche cannon (the build tiles' labels). Lodges use LODGE_BUILDING. */
const SERVICE_WORD: Readonly<Partial<Record<BuildItemId, LocEntry>>> = {
  school: BUILD_LABEL.school,
  patrolHut: BUILD_LABEL.patrolHut,
  patrolHQ: BUILD_LABEL.patrolHQ,
  busDepot: BUILD_LABEL.depot,
  busStation: BUILD_LABEL.busStation,
  groomingShed: BUILD_LABEL.groomingShed,
  pumpHouse: BUILD_LABEL.pumpHouse,
  avalancheCannon: BUILD_LABEL.cannonRow,
};

/** The people employed of the jobs ("–" while the staff are not known). */
function staffOf(r: { staff: number; jobs: number }): JSX.Element {
  return ofTotal(numArg(r.staff, Unit.Integer), numArg(r.jobs, Unit.Integer));
}

/** An own building's word, numbered while its area has two or more of it ("Chalet 2", "Patrol hut 2"). A bus stop has its street instead. */
export function ownWord(r: BuildingRow, t: Translate): JSX.Element | string {
  const id = r.item as BuildItemId;
  const entry = r.kind === BUILDING_KIND.Lodge ? LODGE_BUILDING[id] : SERVICE_WORD[id];
  if (!entry) return DASH;
  if (r.street !== "") return <LocText key="w" entry={HUB_FMT.buildingAt} args={{ NAME: t(entry), STREET: r.street }} />;
  return r.number > 0 ? <LocText key="w" entry={HUB_FMT.lodgeBuildingNumbered} args={{ NAME: t(entry), N: numArg(r.number, Unit.Integer) }} /> : t(entry);
}

/** The row's tooltip: the full name when one may be cut (a player's or a merged building's), the building word under a player's name,
 *  and why a closed or not counted one is (buildingRules.buildingStateTip). There is no
 *  "what a merged building is" line (the merge glyph and the fold's Lodge tier say it). */
function rowTip(r: BuildingRow, t: Translate): JSX.Element {
  const merged = r.kind === BUILDING_KIND.Merged;
  const custom = !merged && r.name !== "";
  const why = buildingStateTip(r);
  const reason = why === "reason" ? MERGE_STATE[r.merge] : undefined;
  return (
    <TipLines lines={[
      (merged || custom) && r.name,
      custom && ownWord(r, t),
      why === "closed" && t(HUB_LOC.buildingsTipClosed),
      why === "tooFar" && <LocText key="far" entry={HUB_FMT.buildingsTipTooFar} args={{ DIST: numArg(SLOPESIDE_M, Unit.Length) }} />,
      !!reason && t(reason),
    ]} />
  );
}

/** An own lodge in short. The seats or the parking spaces may not be known yet. */
function LodgeFold({ r, seat, parking, gain, t }: { r: BuildingRow; seat: LodgeSeatRow | undefined; parking: LodgeParkingRow | undefined; gain: StarGain | null; t: Translate }): JSX.Element {
  const p = seat && seatTipParts(seat);
  return (
    <LodgeCard id={entityId(r.building)} place="hub" gain={gain} cost={r.monthly > 0 ? numArg(r.monthly, Unit.MoneyPerMonth) : undefined}
      f={{
        seats: seat?.seats ?? -1, inside: seat?.inside ?? -1, skiers: seat?.skiers ?? -1, fullest: seat?.fullest ?? -1, fullestMin: seat?.fullestMin ?? -1,
        perMonth: seat?.perMonth ?? -1, cars: parking?.carSpaces ?? -1, noLinkM: p?.noLink ? LUNCH_LINK_M : -1,
      }}
      tip={<TipLines lines={[t(HUB_LOC.guestsTipSeatsAll), p?.noArrivals && t(HUB_LOC.seatsTipNoArrivals), p?.noArrivalsOff && t(HUB_LOC.seatsTipNoArrivalsOff), p?.sinceLoad && t(HUB_LOC.skiersNoteSinceLoad)]} />}>
      {seat && p?.lunches && <InfoLine sub label={t(HUB_LOC.lodgeLunches)} value={numArg(seat.lunches, Unit.Integer)} />}
      <StaffLine r={r} t={t} />
    </LodgeCard>
  );
}

/** The people employed of the jobs. The tooltip parts the jobs in the building's own and the ones it has for the ski area. */
function StaffLine({ r, t }: { r: BuildingRow; t: Translate }): JSX.Element | null {
  if (r.jobs <= 0) return null;
  return (
    <InfoLine sub label={t(HUB_LOC.signRowStaff)} value={staffOf(r)}
      tip={r.carried > 0 ? (
        <TipLines lines={[
          { label: t(HUB_LOC.staffCardOwn), value: numArg(Math.max(0, r.jobs - r.carried), Unit.Integer) },
          { label: t(HUB_LOC.staffCardArea), value: numArg(r.carried, Unit.Integer) },
        ]} />
      ) : undefined} />
  );
}

/** One building: its row, and its facts while its fold is open. */
function BuildingLine({ r, seat, parking, stop, nameOf, gain, ops, area, words, t, children }: {
  r: BuildingRow; seat: LodgeSeatRow | undefined; parking: LodgeParkingRow | undefined; stop: BusStopRow | undefined; nameOf: (e: Entity) => JSX.Element | string;
  /** What the building's kind does for the next star. */
  gain: (part: number) => StarGain | null;
  ops: OperationsState; area: OperationsArea | null; words: readonly string[]; t: Translate;
  /** The notes that stand under the row, open or not. */
  children: ReactNode;
}): JSX.Element {
  const folds = useValue(folds$);
  const id = buildingFoldId(r);
  const last = useValue(foldLast$) === VIEW + "|" + id;
  const fold = buildingFold(r, seat, parking, stop);
  const open = fold.any && isFoldOpen(folds, VIEW, id);
  const merged = r.kind === BUILDING_KIND.Merged;
  const named = merged || r.name !== "";
  const word = buildingWord(r, seat);
  const dim = word !== "open" && word !== "full";
  const does = fold.bus ? hintEntry(r.item as BuildItemId) : null;
  const onSelect = (): void => {
    if (fold.any) toggleFold(VIEW, id);
    if (!open) hubTriggers.focusBuilding(r.building);   // a click that opens (or a row with no fold) flies; one that closes does not
  };
  const tierEntry = merged ? LODGE_TIER[MERGE_TIER_ITEM[r.tier]] : undefined;
  const mergeEntry = merged ? MERGE_STATE[r.merge] : undefined;
  // One box around the row and its card. The pager pages what is in it (fit.tsx pagerRows).
  return (
    <div className={cx(styles.pagerGroup, open ? styles.cardOpen : styles.cardShut)}>
      <Tip tip={rowTip(r, t)}>
        <Button focusKey={FOCUS_DISABLED}
          theme={{ button: cx(styles.infoLine, styles.foldRow, !fold.any && styles.lodgeRow, open && styles.foldRowOpen, open && styles.pagerHold, last && styles.foldRowLast) }}
          onSelect={onSelect}>
          {fold.any && <CardMark open={open} />}
          {merged
            ? <GlyphCard glyph="merge" className={styles.bldIcon} />
            : <AssetIcon src={BUILD_ITEM_ICON[r.item as BuildItemId] ?? ""} className={styles.bldIcon} />}
          <div className={named ? styles.lodgeNameLabel : styles.infoLabel}>{named ? r.name : ownWord(r, t)}</div>
          <StableWidth samples={words} align="end" className={cx(styles.bldWord, dim && styles.flagTextDim)}>{t(BUILDING_WORD[word])}</StableWidth>
        </Button>
      </Tip>
      {open && r.kind === BUILDING_KIND.Lodge && <LodgeFold r={r} seat={seat} parking={parking} gain={gain(STAR_PART.Lodge)} t={t} />}
      {open && fold.staff && r.kind !== BUILDING_KIND.Lodge && <StaffLine r={r} t={t} />}
      {open && fold.ops && <OperationsFold r={r} state={ops} area={area} t={t} />}
      {open && fold.bus && stop && <BusStopCard s={stop} place="hub" nameOf={nameOf} gain={gain(STAR_PART.BusStop)} purpose={does && t(does)} t={t} />}
      {!(open && fold.bus) && <BusWhyLine s={stop} />}
      {open && fold.cannon && <InfoLine sub label={t(HUB_LOC.cardCannonTrails)} value={numArg(r.units, Unit.Integer)} />}
      {open && merged && (
        <>
          <InfoLine sub label={t(HUB_LOC.mergeCardTier)} value={tierEntry ? t(tierEntry) : DASH} />
          <InfoLine sub label={t(HUB_LOC.mergeCardStatus)} value={mergeEntry ? t(mergeEntry) : DASH} />
          <InfoLine sub label={t(HUB_LOC.mergeCardMonthly)} value={<Num value={r.monthly} unit={Unit.MoneyPerMonth} />} />
        </>
      )}
      {children}
    </div>
  );
}

/** Under a cannon's row, open or not: why it clears nothing. */
function CannonIdleLine({ r, t }: { r: BuildingRow; t: Translate }): JSX.Element | null {
  const why = cannonIdle(r);
  if (why === CANNON_IDLE.None) return null;
  return (
    <div className={styles.opsNote}>
      {why === CANNON_IDLE.NoZone ? <LocText entry={HUB_FMT.cannonNoZone} args={{ M: numArg(RULE_DIST_M.cannon, Unit.Length) }} />
        : t(why === CANNON_IDLE.NoPatrol ? HUB_LOC.cannonNoPatrol : why === CANNON_IDLE.TooLow ? HUB_LOC.cannonTooLow : HUB_LOC.cannonTaken)}
    </div>
  );
}

/** The hotels of this ski area, closed to one line: their taken rooms of all (none until the game counted them after a load). A click on a hotel
 *  flies there. */
function HotelsFold({ hotels, header, t }: { hotels: readonly HotelRow[]; header: boolean; t: Translate }): JSX.Element {
  const rooms = (n: number, total: number): JSX.Element | string => total <= 0 ? "" : <LocText entry={HUB_FMT.hotelsRooms} args={{ N: numArg(n, Unit.Integer), TOTAL: numArg(total, Unit.Integer) }} />;
  const walk = { M: numArg(RULE_DIST_M.walk, Unit.Length) };
  const sum = (f: (h: HotelRow) => number): number => hotels.reduce((n, h) => n + f(h), 0);
  return (
    <Fold view={VIEW} id="hotels" header={header} label={t(HUB_LOC.hotelsFold)} value={rooms(sum((h) => h.rented), sum((h) => h.rooms))}
      tip={<LocText entry={HUB_FMT.hotelsTip} args={walk} />}>
      {hotels.map((h) => (
          <Button key={entityId(h.building)} focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.infoLine, styles.foldRow, styles.lodgeRow) }} onSelect={() => hubTriggers.focusBuilding(h.building)}>
            <div className={styles.lodgeNameLabel}>{h.name}</div>
            <div className={styles.infoValue}>{rooms(h.rented, h.rooms)}</div>
          </Button>
      ))}
    </Fold>
  );
}

export function BuildingsView(): JSX.Element {
  const t = useT();
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const all = useValue(buildings$);
  const hotels = useValue(hotels$);
  const seatRows = useValue(lodgeSeats$);
  const parkingRows = useValue(lodgeParking$);
  const ops = useValue(operations$);
  const stopRows = useValue(busStops$);
  const starRows = useValue(resortStars$);
  const runs = useValue(runs$);
  const runLive = useValue(runLive$);
  const live = useMemo(() => runLiveMap(runLive), [runLive]);
  const cur = currentResort(resortEntries(resorts), selected);
  const unlinked = cur.isUnlinked;
  const sign = cur.row && !unlinked ? cur.row.sign : NULL_ENTITY;
  const rows = buildingsOf(all, sign);
  const stars = starsOf(starRows, sign);
  const areaHotels = hotels.filter((h) => sameEntity(h.sign, sign));
  const area = operationsAreaOf(ops, sign);
  const gunless = gunlessOffer(area, runs);
  const pump = gunless ? rows.find((r) => r.kind === BUILDING_KIND.PumpHouse && r.state !== BUILDING_STATE.Destroyed) : undefined;
  const seats = byEntity(seatRows, (r) => r.lodge);
  const parking = byEntity(parkingRows, (r) => r.lodge);
  const stops = byEntity(stopRows, (r) => r.stop);
  // Every word, so the word cell keeps one width whatever the states
  const words = BUILDING_WORDS.map((w) => t(BUILDING_WORD[w]));
  const sections = buildingSections(rows);
  const parted = sections.some((s) => s.id !== "");
  const foldView = rows.length >= BUILDINGS_FOLDED_FROM ? "bldFamiliesMany" : "bldFamilies";
  const nameOf = (e: Entity): JSX.Element | string => {
    const r = rows.find((b) => sameEntity(b.building, e));
    return !r ? DASH : r.name !== "" ? r.name : ownWord(r, t);
  };
  const gain = (part: number): StarGain | null => starGain(stars, part);
  const line = (r: BuildingRow): JSX.Element => {
    const key = `${r.building.index}:${r.building.version}`;
    return (
      <Fragment key={key}>
        <BuildingLine r={r} seat={seats.get(key)} parking={parking.get(key)} stop={stops.get(key)} nameOf={nameOf} gain={gain} ops={ops} area={area} words={words} t={t}>
          <CannonIdleLine r={r} t={t} />
          {r === pump && area && gunless && <GunlessLine key={area.gunsCost} area={area} offer={gunless} t={t} />}
        </BuildingLine>
      </Fragment>
    );
  };
  const hotelsFold = !unlinked && areaHotels.length > 0 && <HotelsFold hotels={areaHotels} header={parted} t={t} />;
  // What the sheds and pump houses do stands with them
  const work = (
    <>
      {guestLossShown(area) && <GuestLossLine area={area} runs={runs} t={t} />}
      {snowOrderShown(area) && <SnowOrderFold area={area} runs={runs} live={live} t={t} />}
    </>
  );
  const has = (id: string): boolean => sections.some((s) => s.id === id);
  return (
    <>
      {rows.length === 0 && <div className={styles.dimLine}>{t(HUB_LOC.buildingsEmpty)}</div>}
      {sections.map((s) => s.id === "" ? <Fragment key="all">{s.rows.map(line)}</Fragment> : (
        <Fragment key={s.id}>
          <Fold view={foldView} id={s.id} header label={t(BUILD_FAMILY_NAME[s.id])} value={`${buildingsTile(s.rows).open} / ${s.rows.length}`}>
            {s.rows.map(line)}
            {s.id === "services" && work}
          </Fold>
          {s.id === "lodges" && hotelsFold}
        </Fragment>
      ))}
      {!has("lodges") && hotelsFold}
      {!has("services") && work}
      {unlinked && (
        <>
          <Divider />
          <div className={styles.noteArea}>
            <div className={styles.note2}>{t(HUB_LOC.buildingsUnlinked)}</div>
          </div>
        </>
      )}
    </>
  );
}
