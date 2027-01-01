/*
 * src/hub/GuestsView.tsx - the Guests view: the months as bars under the line of the next star, the skiers of today by level, what keeps guests away,
 * and four folds with the rest (tourists and residents, residents who ski, lift tickets, seats and parking).
 * Last month is never a fake 0 (hubRules.lastMonthMark): "full" = a whole month, "partial" = counted since the load, "none" = "–".
 * Panel file: subscribes resorts$, selectedResort$, resortLive$, city$, lodgeParking$, lodgeSeats$, resortStars$, history$ (the two parts of a past month). SkierFolds (its own file) adds the
 * skiers of today and "Residents who ski".
 * Engine notes: EngineNotes/GuestsView.tsx.md
 */
import { useValue } from "cs2/api";
import { Unit } from "cs2/l10n";
import { city$, history$, lodgeParking$, lodgeSeats$, resortLive$, resortStars$, resorts$, sameEntity, selectedResort$ } from "../bindings";
import type { CityStats, HistoryArea, LodgeParkingRow, LodgeSeatRow, ResortLive, ResortStarsArea } from "../bindings";
import type { Entity } from "cs2/utils";
import { useT } from "../l10n";
import type { Translate } from "../l10n";
import {
  areaTicketOf, lastMonthMark, lessonsShown, liveOf, lodgeGuests, passesShown, priceTurnedShown, seatTotals, todaySummer, skiDayRoomLeft, skiDayLine, skiDayTip, skiDayWalk, ticketNote,
  RULE_DIST_M, SLOPESIDE_M, tripPlannerNote,
} from "./hubRules";
import type { LastMonthMark, SkiDayLine, TicketNote, TripPlannerNote } from "./hubRules";
import { HUB_FMT, HUB_LOC, LODGE_BUILDING, monthName } from "./hubText";
import { LODGE_SKIER_ROOM } from "./buildItems";
import { Lever, Problem } from "./cardParts";
import { GuestsChart } from "./GuestsChart";
import { Divider, InfoLine, LocText, Num, PagePart, StableWidth, Tip, TipLines, cx, numArg, useNumberSamples } from "./parts";
import type { NumberSamples, TipLine } from "./parts";
import { currentResort, resortEntries } from "./resortData";
import { Fold } from "./fit";
import { ofText, seatTotalTip } from "./LodgeSeats";
import { SkierRows, SkiersNow, TramRides, WinterFolds } from "./SkierFolds";
import { starsOf } from "./starRules";
import styles from "./hub.module.scss";

const DASH = "–";

/* A count cell: numArg (Integer) or "–" for -1. */
function countCell(v: number): JSX.Element | string {
  return numArg(v, Unit.Integer);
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
 * The ski-day state line as ONE text node per branch. N = the skiers that can still come now. The blocked case renders TripPlannerNoteText.
 */
function SkiDayLineText({ l, t, trip, tripName }: { l: ResortLive | null; t: Translate; trip: TripPlannerNote; tripName: string }): JSX.Element {
  if (skiDaysBlocked(l, trip)) return <TripPlannerNoteText note={trip} name={tripName} t={t} />;
  const N = numArg(skiDayRoomLeft(l), Unit.Integer);
  switch (skiDayLine(l)) {
    case "off": return <>{t(HUB_LOC.skiDaysOff)}</>;
    case "signOff": return <>{t(HUB_LOC.skiDaysSignOff)}</>;
    case "noRun": return <>{t(HUB_LOC.skiDaysNoRun)}</>;
    case "noLodge": return <>{t(HUB_LOC.skiDaysNoLodge)}</>;
    case "night": return <>{t(HUB_LOC.skiDaysNight)}</>;
    case "full": return <>{t(HUB_LOC.skiDaysFull)}</>;
    // avalanche debris on the area's road, with the street when C# knows it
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
    case "noLodge": return <LocText entry={HUB_FMT.skiDaysTipNoLodge} args={{ DIST: numArg(SLOPESIDE_M, Unit.Length) }} />;
    case "runs": return t(HUB_LOC.skiDaysTipRuns);
    case "dark": return t(HUB_LOC.skiDaysTipDark);
    case "parking": return <LocText entry={HUB_FMT.skiDaysTipParking} args={{ DIST: numArg(RULE_DIST_M.parking, Unit.Length) }} />;
    case "lifts": return t(HUB_LOC.skiDaysTipLifts);
    case "cutOff": return t(HUB_LOC.skiDaysTipCutOff);
    case "lodges": return <TipLines lines={[t(HUB_LOC.skiDaysTipLodges), ...LODGE_SKIER_ROOM.map(([id, n]) => {
      const name = LODGE_BUILDING[id];
      return { label: name ? t(name) : id, value: numArg(n, Unit.Integer) };
    })]} />;
    default: return undefined;
  }
}

/** States that only say how much room there is, or that it is night. Every other known one keeps guests away. */
const CALM: readonly SkiDayLine[] = ["unknown", "night", "room", "roomRuns", "roomLodges", "roomParking", "roomLifts"];

/* Why no skier can come now, as a problem (in the closed season it is none), or the room that is left. Nothing before the first pass. */
function SkiDayState({ l, t, trip, tripName }: { l: ResortLive | null; t: Translate; trip: TripPlannerNote; tripName: string }): JSX.Element {
  const blocked = skiDaysBlocked(l, trip), state = skiDayLine(l), tip = skiDayLineTip(l, t, trip), text = <SkiDayLineText l={l} t={t} trip={trip} tripName={tripName} />;
  if (!blocked && state === "unknown") return <></>;
  return blocked || !todaySummer(l) && CALM.indexOf(state) < 0 ? <Problem tip={tip}>{text}</Problem> : <Tip tip={tip}><div className={styles.guestState}>{text}</div></Tip>;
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

/* The area's car spaces, each counted once (a lot near two lodges is not counted twice). It
 * shows "–" while none is counted yet (areaSpaces -1). */
function parkingTotal(rows: readonly LodgeParkingRow[]): JSX.Element | string {
  const known = rows.find((r) => r.areaSpaces >= 0);
  return known ? countCell(known.areaSpaces) : DASH;
}

/* The area's seats total: the people inside of the seats over the rows with a known count ("–" while none is known). */
function SeatTotal({ rows, l, t }: { rows: readonly LodgeSeatRow[]; l: ResortLive | null; t: Translate }): JSX.Element {
  const total = seatTotals(rows);
  return <InfoLine label={t(HUB_LOC.guestsGroupSeats)} tip={seatTotalTip(rows, l, t)} value={total.inside < 0 ? DASH : ofText(total.inside, total.seats)} />;
}

/* The closed fold of the room: the seats, or the car spaces of an area whose seats are not known. */
function RoomValue({ seats, parking }: { seats: readonly LodgeSeatRow[]; parking: readonly LodgeParkingRow[] }): JSX.Element {
  const total = seatTotals(seats);
  return total.inside >= 0 ? <LocText entry={HUB_FMT.seatsTaken} args={{ N: numArg(total.inside, Unit.Integer), SEATS: numArg(total.seats, Unit.Integer) }} /> : <>{parkingTotal(parking)}</>;
}

/* The GUESTS header with its Info glyph. The notes are its tooltip. */
function GuestsHeader({ l, city, note, t }: { l: ResortLive | null; city: CityStats; note: TicketNote | null; t: Translate }): JSX.Element {
  return (
    <InfoLine
      header
      label={t(HUB_LOC.sectionGuests)}
      value={note === "open" ? <LocText entry={HUB_FMT.guestsTicket} args={{ PRICE: numArg(areaTicketOf(l, city), Unit.Money) }} /> : undefined}
      tip={<TipLines lines={[
        t(HUB_LOC.guestsNoteWhere),
        !!l && l.thisMonthSinceLoad && t(HUB_LOC.guestsNoteSinceLoad),
        note === "open" && <LocText key="o" entry={HUB_FMT.ticketsNoteOpen} args={{ PRICE: numArg(areaTicketOf(l, city), Unit.Money) }} />,
      ]} />}
    />
  );
}

function SignGuests({ sign, l, area, history, city, parking, seats, samples, t }: {
  sign: Entity; l: ResortLive | null; area: ResortStarsArea | null; history: HistoryArea | null; city: CityStats; parking: readonly LodgeParkingRow[]; seats: readonly LodgeSeatRow[]; samples: NumberSamples; t: Translate;
}): JSX.Element {
  // The last-month numbers show whenever C# sent them (>= 0). The view marks a since-load month "partial".
  const mark = lastMonthMark(l);
  // The months by name (city.month). Last month = the one before, because the ledger only rolls to the next calendar month.
  // A jump leaves last month unknown.
  const thisName = monthName(city.month, t);
  const lastName = monthName(city.month, t, 1);
  const lastNote = lastMonthNote(mark, t);
  /* A last-month value: the number when C# sent one (a whole or a partial month), else "–". */
  const last = (v: number | undefined, money?: boolean): JSX.Element | string =>
    v === undefined || v < 0 ? DASH : money ? <Num value={v} unit={Unit.Money} /> : countCell(v);
  // A row's tooltip: what it counts, then the last-month note (the row's label is not repeated).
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
      // the room for every guest: full lots hold back only those who drive (the state line says how many more can)
      !!l && l.skiDaysRoom >= 0 && l.skiDaysNow >= 0 && <LocText key="now" entry={HUB_FMT.skiDaysTipNow} args={{
        NOW: numArg(l.skiDaysNow, Unit.Integer), CAP: numArg(l.skiDaysRoom, Unit.Integer),
      }} />,
      lastNote,
    ]} />
  );

  // The month heads of the two value columns, drawn as the first row of the open fold (the chart above has the short month names).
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
      {/* the view's named parts (PagePart, the pager's forward button) */}
      <PagePart name={t(HUB_LOC.pageGuestsMonth)} />
      <GuestsHeader l={l} city={city} note={note} t={t} />
      <GuestsChart area={area} history={history} l={l} month={city.month} lastNote={lastNote} />
      <SkiersNow sign={sign} l={l} t={t} />
      <SkiDayState l={l} t={t} trip={tripNote} tripName={tripName} />
      {!!l && l.priceTurnedThisMonth > 0 && (
        <>
          <Problem>{l.priceTurnedThisMonth === 1 ? t(HUB_LOC.guestsPriceLeftOne) : <LocText entry={HUB_FMT.guestsPriceLeftN} args={{ N: numArg(l.priceTurnedThisMonth, Unit.Integer) }} />}</Problem>
          <Lever>{t(HUB_LOC.guestsPriceLever)}</Lever>
        </>
      )}
      <TramRides sign={sign} l={l} t={t} />
      <PagePart name={t(HUB_LOC.pageGuestsLodges)} />
      <Divider />
      {/* who comes: the people at the lodges, the ones who came for a ski day, and the skiers of today. Not all of them ski. */}
      <Fold view="guests" id="who" header label={t(HUB_LOC.guestsGroupWho)} value={countCell(lodgeGuests(l))} tip={t(HUB_LOC.guestsNoteNeverSki)}>
      {heads}
      {/* the tourist groups are a line of the Tourists tooltip */}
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
      <GuestRow
        label={t(HUB_LOC.guestsRowSkiDays)} samples={samples}
        thisMonth={countCell(l ? l.skiDaysThisMonth : -1)} lastMonth={last(l?.skiDaysLastMonth)}
        tip={skiDaysTip}
      />
      <SkierRows sign={sign} l={l} t={t} />
      </Fold>
      <WinterFolds l={l} t={t} />
      {/* group 3: what the gate charged. */}
      <PagePart name={t(HUB_LOC.pageGuestsTickets)} />
      <Fold view="guests" id="tickets" header label={t(HUB_LOC.guestsGroupTickets)} value={l && l.paidThisMonth >= 0 ? <LocText entry={HUB_FMT.guestsPaidN} args={{ N: numArg(l.paidThisMonth, Unit.Integer) }} /> : DASH}>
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
      {/* the ticket money is Finances' Income row */}
      </Fold>
      {/* the area's totals: each lodge's own seats and parking spaces are on its card in the Buildings view */}
      {(seats.length > 0 || parking.length > 0) && (
        <>
          <PagePart name={t(HUB_LOC.pageGuestsSeats)} />
          <Fold view="guests" id="room" header label={t(HUB_LOC.guestsGroupRoom)} value={<RoomValue seats={seats} parking={parking} />}>
            {seats.length > 0 && <SeatTotal rows={seats} l={l} t={t} />}
            {parking.length > 0 && (
              <InfoLine label={t(HUB_LOC.guestsGroupCarSpaces)} value={parkingTotal(parking)}
                tip={<LocText entry={HUB_FMT.guestsTipCarSpacesAll} args={{ DIST: numArg(RULE_DIST_M.parking, Unit.Length) }} />} />
            )}
          </Fold>
        </>
      )}
      {/* the formula estimate "Tourists drawn" gave way to the measured "Tourists in the city" (Overview tourism group). */}
      {tripNote !== "none" && (
        <Tip tip={<TipLines lines={[<TripPlannerNoteText key="n" note={tripNote} name={tripName} t={t} />, t(HUB_LOC.tripPlannerTip)]} />}>
          <div className={styles.noteArea}>
            <div className={styles.note1}><TripPlannerNoteText note={tripNote} name={tripName} t={t} /></div>
          </div>
        </Tip>
      )}
      {/* no tickets are sold, and why */}
      {note !== null && note !== "open" && <div className={styles.guestState}><TicketNoteText note={note} t={t} /></div>}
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
  const stars = useValue(resortStars$);
  const history = useValue(history$);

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
  return <SignGuests sign={sign} l={liveOf(live, sign)} area={starsOf(stars, sign)} history={history.find((h) => h && sameEntity(h.sign, sign)) ?? null} city={city} parking={rows} seats={seats} samples={samples} t={t} />;
}
