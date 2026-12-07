/*
 * src/hub/GuestsView.tsx - the Guests view. It shows arrivals this month and last month, the game-formula tourist estimate, and the notes
 * on what is counted and what tickets do. Two bars share one scale (hubRules.guestBarScale, integer flex-grow via guestBarParts).
 * The table is three Folds (Lodges, Sent, Tickets). Their populations differ by design. The view uses fixed slots only (StableWidth cells,
 * fixed-height note slots), so a state change moves nothing. Last month is never a fake 0 (hubRules.lastMonthMark):
 * "full" = a whole month, "partial" = counted since the load, "none" = -1 shown as "–". Under the folds the view always shows
 * one car space row per active road lodge of the area (lodgeParking$). The Hut, the Summit and an off-road lodge have no row.
 * A row is numbered per building while the area has two of that building. If the player renamed the lodge in the game, the row shows that name.
 * A click flies to the lodge.
 * 1.1 T345b: a "Lodge seats" fold (LodgeSeats.tsx, lodgeSeats$) sits directly above the car spaces, one row per active own lodge, road or not.
 * Panel file: subscribes resorts$, selectedResort$, resortLive$, city$, lodgeParking$, lodgeSeats$. 1.1 hub life: SkierFolds (its own file) adds the
 * "Skiers today" and "Residents on skis" folds after the trips.
 */
import { useValue } from "cs2/api";
import { Unit } from "cs2/l10n";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { city$, hubTriggers, lodgeParking$, lodgeSeats$, resortLive$, resorts$, sameEntity, selectedResort$ } from "../bindings";
import type { BuildItemId, CityStats, LodgeParkingRow, LodgeSeatRow, ResortLive } from "../bindings";
import type { Entity } from "cs2/utils";
import { useT } from "../l10n";
import type { Translate } from "../l10n";
import {
  areaTicketOf, guestBarParts, guestBarScale, lastMonthMark, lessonsShown, liveOf, passesShown, priceTurnedShown, skiDayLine, skiDayTip, skiDayWalk, ticketNote,
  tripPlannerNote,
} from "./hubRules";
import type { LastMonthMark, TicketNote, TripPlannerNote } from "./hubRules";
import { HUB_FMT, HUB_LOC, LODGE_BUILDING, allMonthNames, monthName } from "./hubText";
import { LODGE_SKIER_ROOM } from "./buildItems";
import {
  Divider, FlexBar, InfoLine, LocText, Num, PagePart, StableWidth, SubLine, Tip, TipLines, cx, numArg, useNumberSamples,
} from "./parts";
import type { NumberSamples, TipLine } from "./parts";
import { currentResort, resortEntries } from "./resortData";
import { Fold } from "./fit";
import { LodgeSeats } from "./LodgeSeats";
import { SkierFolds } from "./SkierFolds";
import styles from "./hub.module.scss";

const DASH = "–";

/* A count cell: numArg (Integer) or "–" for -1. */
function countCell(v: number): JSX.Element | string {
  return numArg(v, Unit.Integer);
}

function GuestBar({ label, labels, value, max, samples, tip }: {
  label: JSX.Element | string; labels: readonly JSX.Element[]; value: number; max: number; samples: NumberSamples; tip?: JSX.Element | string;
}): JSX.Element {
  const [fill, rest] = guestBarParts(value, max);
  return (
    <Tip tip={tip}>
      <div className={styles.guestBar}>
        <StableWidth samples={labels} align="start" className={styles.guestLabel}>{label}</StableWidth>
        <FlexBar
          className={styles.guestTrack}
          parts={[{ grow: fill, className: styles.guestFill }, { grow: rest, className: styles.barRest }]}
        />
        <StableWidth samples={samples.count} align="end">{countCell(value)}</StableWidth>
      </div>
    </Tip>
  );
}

function GuestRow({ label, thisMonth, lastMonth, tip, samples }: {
  label: string; thisMonth: JSX.Element | string; lastMonth: JSX.Element | string; tip: JSX.Element; samples: NumberSamples;
}): JSX.Element {
  return (
    <Tip tip={tip}>
      <div className={styles.infoLine}>
        <div className={styles.infoLabel}>{label}</div>
        <StableWidth samples={samples.money} align="end" className={styles.valueCell}>{thisMonth}</StableWidth>
        <StableWidth samples={samples.money} align="end" className={styles.valueCell}>{lastMonth}</StableWidth>
      </div>
    </Tip>
  );
}

/*
 * Ski days are blocked when LeisureSystem or CitizenBehaviorSystem is off (SystemOff, so C# sends no ski-day state).
 * The state line would then read "–". It shows the trip-planner "Off" note instead, so the player does not mistake the block
 * for "before the first pass".
 */
function skiDaysBlocked(l: ResortLive | null, trip: TripPlannerNote): trip is "knownOff" | "unknownOff" {
  return (trip === "knownOff" || trip === "unknownOff") && skiDayLine(l) === "unknown";
}

/*
 * The ski-day state line as ONE text node per branch. N = the capacity at once (skiDaysCap). The blocked case renders
 * TripPlannerNoteText.
 */
function SkiDayLineText({ l, t, trip, tripName }: { l: ResortLive | null; t: Translate; trip: TripPlannerNote; tripName: string }): JSX.Element {
  if (skiDaysBlocked(l, trip)) return <TripPlannerNoteText note={trip} name={tripName} t={t} />;
  const N = numArg(l ? l.skiDaysCap : -1, Unit.Integer);
  switch (skiDayLine(l)) {
    case "off": return <>{t(HUB_LOC.skiDaysOff)}</>;
    case "signOff": return <>{t(HUB_LOC.skiDaysSignOff)}</>;
    case "noRun": return <>{t(HUB_LOC.skiDaysNoRun)}</>;
    case "noLodge": return <>{t(HUB_LOC.skiDaysNoLodge)}</>;
    case "night": return <>{t(HUB_LOC.skiDaysNight)}</>;
    case "full": return <>{t(HUB_LOC.skiDaysFull)}</>;
    // r23/hub (contract 92): avalanche debris on the area's road, with the street when C# knows it
    case "cutOff": return l && l.cutOffRoad ? <LocText entry={HUB_FMT.skiDaysCutOff} args={{ ROAD: l.cutOffRoad }} /> : <>{t(HUB_LOC.skiDaysCutOffNoRoad)}</>;
    case "roomRuns": return <LocText entry={HUB_FMT.skiDaysRoomRuns} args={{ N }} />;
    case "roomLodges": return <LocText entry={HUB_FMT.skiDaysRoomLodges} args={{ N }} />;
    case "roomParking": return <LocText entry={HUB_FMT.skiDaysRoomParking} args={{ N }} />;
    case "roomLifts": return <LocText entry={HUB_FMT.skiDaysRoomLifts} args={{ N }} />;
    case "room": return <LocText entry={HUB_FMT.skiDaysRoom} args={{ N }} />;
    default: return <>{DASH}</>;
  }
}

/* The state line's tooltip. undefined = none. Blocked: TRIP_PLANNER_TIP. Lodges: the lever line, then each tier's skier room. */
function skiDayLineTip(l: ResortLive | null, t: Translate, trip: TripPlannerNote): string | JSX.Element | undefined {
  if (skiDaysBlocked(l, trip)) return t(HUB_LOC.tripPlannerTip);
  switch (skiDayTip(l)) {
    case "off": return t(HUB_LOC.skiDaysTipOff);
    case "noLodge": return t(HUB_LOC.skiDaysTipNoLodge);
    case "runs": return t(HUB_LOC.skiDaysTipRuns);
    case "parking": return t(HUB_LOC.skiDaysTipParking);
    case "lifts": return t(HUB_LOC.skiDaysTipLifts);
    case "cutOff": return t(HUB_LOC.skiDaysTipCutOff);
    case "lodges": return <TipLines lines={[t(HUB_LOC.skiDaysTipLodges), ...LODGE_SKIER_ROOM.map(([id, n]) => {
      const name = LODGE_BUILDING[id];
      return { label: name ? t(name) : id, value: numArg(n, Unit.Integer) };
    })]} />;
    default: return undefined;
  }
}

/* The last-month note of a tooltip: partial -> GUESTS_LAST_PARTIAL, none -> GUESTS_LAST_NA, full -> nothing. */
function lastMonthNote(mark: LastMonthMark, t: Translate): string | false {
  return mark === "partial" ? t(HUB_LOC.guestsLastPartial) : mark === "none" ? t(HUB_LOC.guestsLastNa) : false;
}

/* The ticket note while tickets are not sold (the "open" sentence lives in the header tooltip). */
function TicketNoteText({ note, t }: { note: TicketNote; t: Translate }): JSX.Element {
  switch (note) {
    case "noEfficiency": return <>{t(HUB_LOC.ticketsNoteNoEfficiency)}</>;
    case "nothingOpen": return <>{t(HUB_LOC.ticketsNoteNothingOpen)}</>;
    case "notKnownYet": return <>{t(HUB_LOC.ticketsNoteNotKnownYet)}</>;
    default: return <>{t(HUB_LOC.ticketsNoteOff)}</>;
  }
}

/*
 * The trip-planner note as ONE text node per branch. NAME = the C# label (CityStats.tripPlanner: a known mod's name, or names
 * joined ", "). "none" renders nothing.
 */
function TripPlannerNoteText({ note, name, t }: { note: TripPlannerNote; name: string; t: Translate }): JSX.Element {
  switch (note) {
    case "known": return <LocText entry={HUB_FMT.tripPlannerNote} args={{ NAME: name }} />;
    case "knownOff": return <LocText entry={HUB_FMT.tripPlannerNoteOff} args={{ NAME: name }} />;
    case "unknown": return <>{t(HUB_LOC.tripPlannerNoteUnknown)}</>;
    case "unknownOff": return <>{t(HUB_LOC.tripPlannerNoteUnknownOff)}</>;
    default: return <></>;
  }
}

/*
 * One row per active road lodge of the area (LodgeParkingRow, C# order). The row reads "Car spaces at {NAME}", with the count or "–"
 * before the first census. {NAME} is the building word, or "Chalet 2" (LODGE_BUILDING_NUMBERED) while the area has two or more of that building.
 * Own lodges only: a merged building has no parking row, so a tier name never shows here (DECISIONS 621).
 * The number is C#'s and C# persists it on the lodge, so it stays the same across saves. If the player renamed the lodge in the game,
 * the row shows that name instead (contract 31, `name`). C# cleans the name to one line of at most 64 characters, the game's rename
 * field length. The name is a plain string argument, never an element (gate R19). It uses the player-name label class (ellipsis, as the
 * game cuts long names in its own lists, and the layout test allows it). The whole row text leads the tooltip. The row is a Button
 * like a Fold row: a click flies to the lodge. It has no chevron, so lodgeRow puts its text at the plain rows' indent
 * (10rem, not the fold's 4rem). No road lodge: no row.
 */
function LodgeParkingLines({ rows, samples, t }: { rows: readonly LodgeParkingRow[]; samples: NumberSamples; t: Translate }): JSX.Element {
  return (
    <>
      {rows.map((r) => {
        const building = LODGE_BUILDING[r.item as BuildItemId];
        const custom = r.name !== "";
        const name = custom ? r.name
          : !building ? DASH
            : r.number > 0 ? <LocText entry={HUB_FMT.lodgeBuildingNumbered} args={{ NAME: t(building), N: numArg(r.number, Unit.Integer) }} />
              : t(building);
        const tip = custom
          ? <TipLines lines={[<LocText key="n" entry={HUB_FMT.guestsRowCarSpaces} args={{ NAME: r.name }} />, t(HUB_LOC.guestsTipCarSpaces)]} />
          : t(HUB_LOC.guestsTipCarSpaces);
        return (
          <Tip key={`${r.lodge.index}:${r.lodge.version}`} tip={tip}>
            <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.infoLine, styles.foldRow, styles.lodgeRow) }} onSelect={() => hubTriggers.focusBuilding(r.lodge)}>
              <div className={custom ? styles.lodgeNameLabel : styles.infoLabel}><LocText entry={HUB_FMT.guestsRowCarSpaces} args={{ NAME: name }} /></div>
              <StableWidth samples={samples.count} align="end">{countCell(r.carSpaces)}</StableWidth>
            </Button>
          </Tip>
        );
      })}
    </>
  );
}

/* The area's car spaces, each counted once (contract 86, r12: the rows' sum counted a lot near two lodges twice, Corwen 1,072 for 536). It
 * shows "–" while none is counted yet (areaSpaces -1). */
function parkingTotal(rows: readonly LodgeParkingRow[]): JSX.Element | string {
  const known = rows.find((r) => r.areaSpaces >= 0);
  return known ? countCell(known.areaSpaces) : DASH;
}

/* The GUESTS header with its Info glyph. The notes are its tooltip. */
function GuestsHeader({ l, city, note, t }: { l: ResortLive | null; city: CityStats; note: TicketNote | null; t: Translate }): JSX.Element {
  return (
    <InfoLine
      header
      info
      label={t(HUB_LOC.sectionGuests)}
      tip={<TipLines lines={[
        t(HUB_LOC.guestsNoteWhere),
        !!l && l.thisMonthSinceLoad && t(HUB_LOC.guestsNoteSinceLoad),
        note === "open" && <LocText key="o" entry={HUB_FMT.ticketsNoteOpen} args={{ PRICE: numArg(areaTicketOf(l, city), Unit.Money) }} />,
      ]} />}
    />
  );
}

function SignGuests({ sign, l, city, parking, seats, samples, t }: {
  sign: Entity; l: ResortLive | null; city: CityStats; parking: readonly LodgeParkingRow[]; seats: readonly LodgeSeatRow[]; samples: NumberSamples; t: Translate;
}): JSX.Element {
  // The last-month numbers show whenever C# sent them (>= 0). The view marks a since-load month "partial".
  const mark = lastMonthMark(l);
  const thisMonth = l ? l.guestsThisMonth : -1;
  const lastMonth = l && l.guestsLastMonth >= 0 ? l.guestsLastMonth : -1;
  // A fixed ladder (50, 100, 200, 500, ...) instead of the larger month.
  const scale = guestBarScale(thisMonth, lastMonth);
  // The months by name (city.month). Last month = the one before, because the ledger only rolls to the next calendar month.
  // A jump leaves last month unknown. Bars, column heads and the row tooltips all carry the bare name (the column cells are the money
  // sample's width).
  const thisName = monthName(city.month, t);
  const lastName = monthName(city.month, t, 1);
  const thisLabel = <LocText entry={HUB_FMT.guestsMonthThis} args={{ MONTH: thisName }} />;
  // DECISIONS 677: the bar label is the plain month name. A partial month says so in its rows' tooltips (lastNote: GUESTS_LAST_PARTIAL).
  const lastLabel = <LocText entry={HUB_FMT.guestsMonthLast} args={{ MONTH: lastName }} />;
  /*
   * Bar label samples: every month name, so the track keeps its width whatever the month.
   */
  const barLabels = allMonthNames(t).map((n, i) => <LocText key={i} entry={HUB_FMT.guestsMonthLast} args={{ MONTH: n }} />);
  const lastNote = lastMonthNote(mark, t);
  const scaleLine = <LocText key="s" entry={HUB_FMT.guestsBarScale} args={{ MAX: numArg(scale, Unit.Integer) }} />;
  /* A last-month value: the number when C# sent one (a whole or a partial month), else "–". */
  const last = (v: number | undefined, money?: boolean): JSX.Element | string =>
    v === undefined || v < 0 ? DASH : money ? <Num value={v} unit={Unit.Money} /> : countCell(v);
  // A row's tooltip: what it counts, then the last-month note (the row's label is not repeated: DECISIONS 613).
  const rowTip = (body: string | JSX.Element, ...more: Array<TipLine | false>): JSX.Element =>
    <TipLines lines={[body, ...more, lastNote]} />;
  const note = l ? ticketNote(l.ticketGate, areaTicketOf(l, city)) : null;
  // The trip-planner note ("none" in a base-game city: no line).
  const tripNote = tripPlannerNote(city);
  const tripName = typeof city.tripPlanner === "string" ? city.tripPlanner : "";
  // The Ski days row's tooltip. Skipped lines are false.
  const skiDaysTip = (
    <TipLines lines={[
      t(HUB_LOC.guestsTipSkiDays),
      !!l && l.skiDaysSent >= 0 && <LocText key="sent" entry={HUB_FMT.skiDaysTipSent} args={{
        MONTH: thisName, SENT: numArg(l.skiDaysSent, Unit.Integer), ARRIVED: numArg(l.skiDaysThisMonth, Unit.Integer),
      }} />,
      !!l && l.skiDaysSent >= 0 && <LocText key="split" entry={HUB_FMT.skiDaysTipSplit} args={{
        WALK: numArg(skiDayWalk(l), Unit.Integer), CAR: numArg(l.skiDaysSentCar, Unit.Integer), FAR: numArg(l.skiDaysSentNoCar, Unit.Integer),
      }} />,
      !!l && l.skiDaysCap >= 0 && l.skiDaysNow >= 0 && <LocText key="now" entry={HUB_FMT.skiDaysTipNow} args={{
        NOW: numArg(l.skiDaysNow, Unit.Integer), CAP: numArg(l.skiDaysCap, Unit.Integer),
      }} />,
      lastNote,
    ]} />
  );

  // The month heads of the two value columns, drawn as the first row of the open fold (the bars above carry the month names).
  const heads = (
    <div className={styles.colHeads}>
      <div className={styles.colHeadSpacer} />
      {/* heads measured in the row font (S), labels in XS - aligned with GuestRow's cells. */}
      <StableWidth samples={samples.money} align="end" className={cx(styles.valueCell, styles.colHeadCell)}>
        <span className={styles.colLabel}>{thisName}</span>
      </StableWidth>
      <StableWidth samples={samples.money} align="end" className={cx(styles.valueCell, styles.colHeadCell)}>
        <span className={styles.colLabel}>{lastName}</span>
      </StableWidth>
    </div>
  );

  return (
    <>
      {/* T283: the view's named parts (PagePart, the pager's forward button) */}
      <PagePart name={t(HUB_LOC.pageGuestsMonth)} />
      <GuestsHeader l={l} city={city} note={note} t={t} />
      <GuestBar label={thisLabel} labels={barLabels} value={thisMonth} max={scale} samples={samples}
        tip={<TipLines lines={[thisLabel, scaleLine]} />} />
      <GuestBar label={lastLabel} labels={barLabels} value={lastMonth} max={scale} samples={samples}
        tip={<TipLines lines={[lastLabel, lastNote, scaleLine]} />} />
      <PagePart name={t(HUB_LOC.pageGuestsLodges)} />
      <Divider />
      {/* group 1: the people at the lodges (open or not), and the note that not all of them ski. */}
      <Fold view="guests" id="lodges" header label={t(HUB_LOC.guestsGroupLodges)} tip={t(HUB_LOC.guestsNoteNeverSki)}>
      {heads}
      {/* the tourist groups are a line of the Tourists tooltip (DECISIONS 613) */}
      <GuestRow
        label={t(HUB_LOC.guestsRowTourists)} samples={samples}
        thisMonth={countCell(l ? l.touristsThisMonth : -1)} lastMonth={last(l?.touristsLastMonth)}
        tip={rowTip(t(HUB_LOC.guestsTipTourists),
          { label: t(HUB_LOC.guestsRowGroups), value: countCell(l ? l.touristGroupsThisMonth : -1) },
          t(HUB_LOC.guestsTipGroups))}
      />
      <GuestRow
        label={t(HUB_LOC.guestsRowResidents)} samples={samples}
        thisMonth={countCell(l ? l.residentsThisMonth : -1)} lastMonth={last(l?.residentsLastMonth)}
        tip={rowTip(t(HUB_LOC.guestsTipResidents))}
      />
      </Fold>
      {/* group 2: the Ski days row and its state line. */}
      <PagePart name={t(HUB_LOC.pageGuestsTrips)} />
      <Fold view="guests" id="sent" header label={t(HUB_LOC.guestsGroupSent)}>
      {heads}
      <GuestRow
        label={t(HUB_LOC.guestsRowSkiDays)} samples={samples}
        thisMonth={countCell(l ? l.skiDaysThisMonth : -1)} lastMonth={last(l?.skiDaysLastMonth)}
        tip={skiDaysTip}
      />
      <SubLine tip={skiDayLineTip(l, t, tripNote)}><SkiDayLineText l={l} t={t} trip={tripNote} tripName={tripName} /></SubLine>
      </Fold>
      {/* 1.1 hub life (H-B): on the trails today (this area) and the city's resident skiers, between the trips and the tickets. */}
      <SkierFolds sign={sign} l={l} t={t} />
      {/* group 3: what the gate charged. */}
      <PagePart name={t(HUB_LOC.pageGuestsTickets)} />
      <Fold view="guests" id="tickets" header label={t(HUB_LOC.guestsGroupTickets)}>
      {heads}
      <GuestRow
        label={t(HUB_LOC.guestsRowPaid)} samples={samples}
        thisMonth={countCell(l ? l.paidThisMonth : -1)} lastMonth={last(l?.paidLastMonth)}
        tip={rowTip(<LocText entry={HUB_FMT.guestsTipPaid} args={{
          MONTH: thisName, GUESTS: countCell(l ? l.guestsThisMonth : -1), PAID: countCell(l ? l.paidThisMonth : -1),
          HOLDERS: countCell(l ? l.passHoldersThisMonth : -1),
          UNPAID: countCell(l ? l.unpaidThisMonth : -1), FREE: countCell(l ? l.freeThisMonth : -1),
        }} />)}
      />
      {passesShown(l, city) && (
        <GuestRow
          label={t(HUB_LOC.guestsRowPassHolders)} samples={samples}
          thisMonth={countCell(l ? l.passHoldersThisMonth : -1)} lastMonth={last(l?.passHoldersLastMonth)}
          tip={rowTip(t(HUB_LOC.guestsTipPassHolders))}
        />
      )}
      {lessonsShown(l) && (
        <GuestRow
          label={t(HUB_LOC.guestsRowLessons)} samples={samples}
          thisMonth={countCell(l ? l.lessonsThisMonth : -1)} lastMonth={last(l?.lessonsLastMonth)}
          tip={rowTip(t(HUB_LOC.guestsTipLessons))}
        />
      )}
      {priceTurnedShown(l) && (
        <GuestRow
          label={t(HUB_LOC.guestsRowPriceTurned)} samples={samples}
          thisMonth={countCell(l ? l.priceTurnedThisMonth : -1)} lastMonth={last(l?.priceTurnedLastMonth)}
          tip={rowTip(t(HUB_LOC.guestsTipPriceTurned))}
        />
      )}
      {/* the ticket money is Finances' Income row (DECISIONS 613) */}
      </Fold>
      {/* 1.1 T345b: the lodge seats fold sits directly above the car spaces. The page part names whichever lodge fold starts the part. */}
      {seats.length > 0 ? <PagePart name={t(HUB_LOC.pageGuestsSeats)} /> : parking.length > 0 && <PagePart name={t(HUB_LOC.pageGuestsParking)} />}
      <Divider />
      {seats.length > 0 && <LodgeSeats rows={seats} l={l} t={t} />}
      {seats.length > 0 && parking.length > 0 && <PagePart name={t(HUB_LOC.pageGuestsParking)} />}
      {/* group 4: the car spaces, one row per road lodge under one header whose value is their total ("–" before the first count). */}
      {parking.length > 0 && (
        <Fold view="guests" id="parking" header label={t(HUB_LOC.guestsGroupCarSpaces)} tip={t(HUB_LOC.guestsTipCarSpacesAll)}
          value={parkingTotal(parking)}>
          <LodgeParkingLines rows={parking} samples={samples} t={t} />
        </Fold>
      )}
      {/* T225 (DECISIONS 668): the formula estimate "Tourists drawn" gave way to the measured "Tourists in the city" (Overview tourism group). */}
      {tripNote !== "none" && (
        <Tip tip={<TipLines lines={[<TripPlannerNoteText key="n" note={tripNote} name={tripName} t={t} />, t(HUB_LOC.tripPlannerTip)]} />}>
          <div className={styles.noteArea}>
            <div className={styles.note1}><TripPlannerNoteText note={tripNote} name={tripName} t={t} /></div>
          </div>
        </Tip>
      )}
      <Divider />
      {/* The ticket note has no tooltip: it would only repeat the note, which wraps instead of being cut (2026-11-02, DECISIONS 568). */}
      <div className={styles.noteArea}>
        {note !== null && note !== "open" ? (
          <div className={styles.note1}><TicketNoteText note={note} t={t} /></div>
        ) : (
          <div className={styles.note1}>{note === null ? DASH : ""}</div>
        )}
      </div>
    </>
  );
}

export function GuestsView(): JSX.Element {
  const t = useT();
  const samples = useNumberSamples();
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const live = useValue(resortLive$);
  const city = useValue(city$);
  const parking = useValue(lodgeParking$);
  const seatRows = useValue(lodgeSeats$);

  const cur = currentResort(resortEntries(resorts), selected);
  if (!cur.row || cur.isUnlinked) {
    return (
      <>
        <InfoLine header label={t(HUB_LOC.sectionGuests)} />
        <div className={styles.noteArea}>
          <div className={styles.note2}>{t(HUB_LOC.unlinkedNote)}</div>
        </div>
      </>
    );
  }
  const sign = cur.row.sign;
  const rows = parking.filter((r) => sameEntity(r.sign, sign));
  const seats = seatRows.filter((r) => sameEntity(r.sign, sign));
  return <SignGuests sign={sign} l={liveOf(live, sign)} city={city} parking={rows} seats={seats} samples={samples} t={t} />;
}
