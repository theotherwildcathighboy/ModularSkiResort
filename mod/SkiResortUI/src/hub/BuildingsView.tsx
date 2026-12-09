/*
 * src/hub/BuildingsView.tsx - r30 buildings (contract 95, DECISIONS 821, docs/research/1.1/OOUX-OBJECT-MAP.md V1): the Buildings view, one list of
 * every building of the shown ski area (or of none, in the Not linked view), in C#'s order: our lodges, merged lodges, the school, patrol huts
 * and HQs, the bus depot (BuildingRow, buildings$).
 * A row: the building's card (a merged one: the merge glyph card), its name (the player's name, else the building word, numbered while the area
 * has two of it; a merged building's own name, cut with an ellipsis like every player name), and one state word (buildingRules.buildingWord:
 * Open, Full, Closed, Deactivated, Destroyed, Not counted) in a fixed-width cell. A click flies to the building (focusBuilding).
 * A row with facts is a fold (folds$ "buildings", one id per building, independent like every fold, T299): the click that opens it also flies.
 * - Own lodge: Seats (LodgeSeats.tsx SeatLine over its LodgeSeatRow) and Car spaces (its LodgeParkingRow), each while C# lists that lodge there.
 *   These rows left the Guests view, which keeps the totals.
 * - Merged building: Lodge tier, Status (MERGE_STATE), Monthly fee (the old Overview "Merged buildings" fold, which left the Attraction view).
 * - School, patrol, depot: no fold (their numbers are vanilla's info panel; the area's patrol share stays on the Attraction view's Mountain fold).
 * Panel file (gate R11): subscribes resorts$, selectedResort$, buildings$, lodgeSeats$, lodgeParking$ (no Demand: the joins are by entity).
 */
import { useValue } from "cs2/api";
import { Unit } from "cs2/l10n";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { BUILDING_KIND, NULL_ENTITY, buildings$, hubTriggers, lodgeParking$, lodgeSeats$, resorts$, selectedResort$ } from "../bindings";
import type { BuildItemId, BuildingRow, LodgeParkingRow, LodgeSeatRow } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import { BUILDING_WORDS, buildingFold, buildingFoldId, buildingStateTip, buildingWord, buildingsOf, byEntity } from "./buildingRules";
import { BUILD_ITEM_ICON } from "./buildItems";
import { GlyphCard } from "./buildTiles";
import { GLYPH_FOLD_CLOSED, GLYPH_FOLD_OPEN } from "./fit";
import { RULE_DIST_M, SLOPESIDE_M } from "./hubRules";
import { foldLast$, folds$, isFoldOpen, toggleFold } from "./hubState";
import { BUILDING_WORD, BUILD_LABEL, HUB_FMT, HUB_LOC, LODGE_BUILDING, LODGE_TIER } from "./hubText";
import { SeatLine } from "./LodgeSeats";
import { MERGE_STATE, MERGE_TIER_ITEM } from "./MergeCard";
import { AssetIcon, Divider, Glyph, InfoLine, LocText, Num, StableWidth, Tip, TipLines, cx, numArg } from "./parts";
import { currentResort, resortEntries } from "./resortData";
import styles from "./hub.module.scss";

const VIEW = "buildings";
const DASH = "–";

/** The short word of an own school, patrol or depot (the build tiles' labels). Lodges use LODGE_BUILDING. */
const SERVICE_WORD: Readonly<Partial<Record<BuildItemId, LocEntry>>> = {
  school: BUILD_LABEL.school,
  patrolHut: BUILD_LABEL.patrolHut,
  patrolHQ: BUILD_LABEL.patrolHQ,
  busDepot: BUILD_LABEL.depot,
};

/** An own building's word, numbered while its area has two or more of it ("Chalet 2", "Patrol hut 2"). */
function ownWord(r: BuildingRow, t: Translate): JSX.Element | string {
  const id = r.item as BuildItemId;
  const entry = r.kind === BUILDING_KIND.Lodge ? LODGE_BUILDING[id] : SERVICE_WORD[id];
  if (!entry) return DASH;
  return r.number > 0 ? <LocText key="w" entry={HUB_FMT.lodgeBuildingNumbered} args={{ NAME: t(entry), N: numArg(r.number, Unit.Integer) }} /> : t(entry);
}

/** The row's tooltip: the full name when one may be cut (a player's or a merged building's), the building word under a player's name,
 *  and why a closed or not counted one is (buildingRules.buildingStateTip; r33: a Not counted row showed only its name). r31 sweep: no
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

/** One building: its row, and its facts while its fold is open. */
function BuildingLine({ r, seat, parking, words, t }: {
  r: BuildingRow; seat: LodgeSeatRow | undefined; parking: LodgeParkingRow | undefined; words: readonly string[]; t: Translate;
}): JSX.Element {
  const folds = useValue(folds$);
  const id = buildingFoldId(r);
  const last = useValue(foldLast$) === VIEW + "|" + id;
  const fold = buildingFold(r, seat, parking);
  const open = fold.any && isFoldOpen(folds, VIEW, id);
  const merged = r.kind === BUILDING_KIND.Merged;
  const named = merged || r.name !== "";
  const word = buildingWord(r, seat);
  const dim = word !== "open" && word !== "full";
  const onSelect = (): void => {
    if (fold.any) toggleFold(VIEW, id);
    if (!open) hubTriggers.focusBuilding(r.building);   // a click that opens (or a row with no fold) flies; one that closes does not
  };
  const tierEntry = merged ? LODGE_TIER[MERGE_TIER_ITEM[r.tier]] : undefined;
  const mergeEntry = merged ? MERGE_STATE[r.merge] : undefined;
  return (
    <>
      <Tip tip={rowTip(r, t)}>
        <Button focusKey={FOCUS_DISABLED}
          theme={{ button: cx(styles.infoLine, styles.foldRow, !fold.any && styles.lodgeRow, open && styles.foldRowOpen, last && styles.foldRowLast) }}
          onSelect={onSelect}>
          {fold.any && <Glyph src={open ? GLYPH_FOLD_OPEN : GLYPH_FOLD_CLOSED} className={styles.foldMark} />}
          {merged
            ? <GlyphCard glyph="merge" className={styles.bldIcon} />
            : <AssetIcon src={BUILD_ITEM_ICON[r.item as BuildItemId] ?? ""} className={styles.bldIcon} />}
          <div className={named ? styles.lodgeNameLabel : styles.infoLabel}>{named ? r.name : ownWord(r, t)}</div>
          <StableWidth samples={words} align="end" className={cx(styles.bldWord, dim && styles.flagTextDim)}>{t(BUILDING_WORD[word])}</StableWidth>
        </Button>
      </Tip>
      {open && fold.seats && seat && <SeatLine r={seat} t={t} />}
      {open && fold.carSpaces && parking && (
        <InfoLine sub label={t(HUB_LOC.guestsGroupCarSpaces)} value={numArg(parking.carSpaces, Unit.Integer)}
          tip={<LocText entry={HUB_FMT.guestsTipCarSpaces} args={{ DIST: numArg(RULE_DIST_M.parking, Unit.Length) }} />} />
      )}
      {open && merged && (
        <>
          <InfoLine sub label={t(HUB_LOC.mergeCardTier)} value={tierEntry ? t(tierEntry) : DASH} />
          <InfoLine sub label={t(HUB_LOC.mergeCardStatus)} value={mergeEntry ? t(mergeEntry) : DASH} />
          <InfoLine sub label={t(HUB_LOC.mergeCardMonthly)} value={<Num value={r.monthly} unit={Unit.MoneyPerMonth} />} />
        </>
      )}
    </>
  );
}

export function BuildingsView(): JSX.Element {
  const t = useT();
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const all = useValue(buildings$);
  const seatRows = useValue(lodgeSeats$);
  const parkingRows = useValue(lodgeParking$);
  const cur = currentResort(resortEntries(resorts), selected);
  const unlinked = cur.isUnlinked;
  const rows = buildingsOf(all, cur.row && !unlinked ? cur.row.sign : NULL_ENTITY);
  const seats = byEntity(seatRows, (r) => r.lodge);
  const parking = byEntity(parkingRows, (r) => r.lodge);
  // Every word, so the word cell keeps one width whatever the states
  const words = BUILDING_WORDS.map((w) => t(BUILDING_WORD[w]));
  return (
    <>
      {rows.length === 0 ? (
        <div className={styles.dimLine}>{t(HUB_LOC.buildingsEmpty)}</div>
      ) : rows.map((r) => {
        const key = `${r.building.index}:${r.building.version}`;
        return <BuildingLine key={key} r={r} seat={seats.get(key)} parking={parking.get(key)} words={words} t={t} />;
      })}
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
