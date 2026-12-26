/*
 * src/hub/hubText.ts - every player-facing string of the hub panel: locale key + English fallback.
 * Every entry is a literal `[key, english]` tuple (gate R4 compares each with mod/SkiResortMod/LocaleEN.cs). An entry whose English
 * holds "{" lives in HUB_FMT only (gate rules R5 / R13). Numbers are always arguments (parts.tsx numArg). Texts with "TIP" in the key have at most
 * 25 words (two lift-money tips have own caps). CatalogGuardTests guards the texts that bake in catalog numbers. Glyphs: the safe
 * list of tools/check-bundle.js. US spelling only.
 * Engine notes: EngineNotes/hubText.ts.md
 */
import type { LocEntry } from "../l10n";
import { BAND, clampGladeLevel } from "../bindings";
import type { BuildItemId, RunKind } from "../bindings";
import type { DemandWord, NextVariant, StatusWord } from "./hubRules";
import { monthShortCut } from "./hubRules";
import type { BuildingWord } from "./buildingRules";
import { euClassOf, isEuropean } from "./units";

/* Plain entries (no placeholder). */
export const HUB_LOC = {
  sectionFailed: ["SkiResort.Hub.SECTION_FAILED", "This part of the hub failed. Details are in the mod log."],
  sectionTrees: ["SkiResort.Hub.SECTION[Trees]", "Trees"],
  /* the snow report (the Welcome Sign card, the status tooltip) */
  snowReportTitle: ["SkiResort.Hub.SNOW_REPORT[Title]", "Snow report"],
  snowReportNow: ["SkiResort.Hub.SNOW_REPORT[Now]", "Snowfall now"],
  snowNowNone: ["SkiResort.Hub.SNOW_NOW[None]", "None"],
  snowNowLight: ["SkiResort.Hub.SNOW_NOW[Light]", "Light"],
  snowNowSteady: ["SkiResort.Hub.SNOW_NOW[Steady]", "Steady"],
  snowNowHeavy: ["SkiResort.Hub.SNOW_NOW[Heavy]", "Heavy"],
  snowReportDepth: ["SkiResort.Hub.SNOW_REPORT[Depth]", "Snow depth"],
  snowReportNew24: ["SkiResort.Hub.SNOW_REPORT[New24]", "New snow, 24 hours"],
  snowReportNew24Tip: ["SkiResort.Hub.SNOW_REPORT[New24Tip]", "One game day stands for a whole month."],
  snowReportSummit: ["SkiResort.Hub.SNOW_REPORT[Summit]", "Summit"],
  snowReportBase: ["SkiResort.Hub.SNOW_REPORT[Base]", "Base"],
  snowReportTemp: ["SkiResort.Hub.SNOW_REPORT[Temp]", "Temperature"],
  snowReportSeason: ["SkiResort.Hub.SNOW_REPORT[Season]", "Season snowfall"],
  snowReportNotMeasured: ["SkiResort.Hub.SNOW_REPORT[NotMeasured]", "Snow depth is not measured yet."],
  snowReportNoRuns: ["SkiResort.Hub.SNOW_REPORT[NoRuns]", "No trails yet."],
  /* the snow stake's unit, above its scale */
  snowStakeIn: ["SkiResort.Hub.SNOW_REPORT[StakeIn]", "in"],
  snowStakeCm: ["SkiResort.Hub.SNOW_REPORT[StakeCm]", "cm"],

  /* Sync Resort: the Overview's Sync card. SYNC_STEP below holds one sentence per SkiSyncCatalog step */
  syncTitle: ["SkiResort.Hub.SYNC_CARD[Title]", "Sync resort"],
  syncTip: ["SkiResort.Hub.SYNC_CARD[Tip]", "Updates objects built before a change. Free. No undo."],
  syncKeep: ["SkiResort.Hub.SYNC_CARD[Keep]", "Keep as is"],
  syncKeepTip: ["SkiResort.Hub.SYNC_CARD[KeepTip]", "Not offered again for this update."],
  syncClose: ["SkiResort.Hub.SYNC_CARD[Close]", "Close"],
  syncEmpty: ["SkiResort.Hub.SYNC_CARD[Empty]", "Everything in this area is up to date."],
  syncStateQueued: ["SkiResort.Hub.SYNC_STATE[Queued]", "Waiting"],
  syncStateWorking: ["SkiResort.Hub.SYNC_STATE[Working]", "Working"],
  syncStateFailed: ["SkiResort.Hub.SYNC_STATE[Failed]", "Not synced"],
  syncStateHandEdited: ["SkiResort.Hub.SYNC_STATE[HandEdited]", "Edited by hand, skipped"],
  syncStepPatrolParts: ["SkiResort.Hub.SYNC_STEP[PatrolParts]", "Gets the parts its building has now, such as the firewood pile."],

  /* the building card (BuildingCard.tsx): titles, the four headings, the lines without a number (those with one: HUB_FMT card*) */
  cardTitleHotel: ["SkiResort.Hub.CARD[Hotel]", "Ski area hotel"],
  cardTitleUsed: ["SkiResort.Hub.CARD[Used]", "Used as a lodge"],
  cardSlotDoes: ["SkiResort.Hub.CARD_SLOT[Does]", "Does"],
  cardSlotNow: ["SkiResort.Hub.CARD_SLOT[Now]", "Now"],
  cardSlotCosts: ["SkiResort.Hub.CARD_SLOT[Costs]", "Costs"],
  cardSlotHelps: ["SkiResort.Hub.CARD_SLOT[Helps]", "Better"],
  cardHotelFree: ["SkiResort.Hub.CARD_LINE[HotelFree]", "Nothing."],
  cardHotelRoomsFree: ["SkiResort.Hub.CARD_LINE[HotelRoomsFree]", "Raise the attraction."],
  cardHotelFull: ["SkiResort.Hub.CARD_LINE[HotelFull]", "Add a hotel nearby."],
  cardRooms: ["SkiResort.Hub.CARD_ROW[Rooms]", "Rooms taken"],
  cardGuestsSkiing: ["SkiResort.Hub.CARD_ROW[Skiing]", "Guests skiing"],
  cardSeats: ["SkiResort.Hub.CARD_ROW[Seats]", "Seats taken"],
  cardCars: ["SkiResort.Hub.CARD_ROW[Cars]", "Car spaces"],
  cardLessons: ["SkiResort.Hub.CARD_ROW[Lessons]", "Lessons this month"],
  cardInUse: ["SkiResort.Hub.CARD_ROW[InUse]", "In use"],
  cardMissed: ["SkiResort.Hub.CARD_ROW[Missed]", "Trails missed"],
  cardBus: ["SkiResort.Hub.CARD_ROW[Bus]", "Lodges by bus"],
  cardCannonTrails: ["SkiResort.Hub.CARD_ROW[CannonTrails]", "Trails covered"],
  cardCannonShots: ["SkiResort.Hub.CARD_ROW[CannonShots]", "Shots this season"],
  cannonNoPatrol: ["SkiResort.Hub.CANNON[NoPatrol]", "No patrol here to fire it."],
  cannonTooLow: ["SkiResort.Hub.CANNON[TooLow]", "The cannon stands below the start zone. Build it higher."],
  cannonTaken: ["SkiResort.Hub.CANNON[Taken]", "Another cannon covers its trails."],
  cardAddParking: ["SkiResort.Hub.CARD_LINE[AddParking]", "Add parking."],
  cardAddLodge: ["SkiResort.Hub.CARD_LINE[AddLodge]", "Add a lodge."],
  cardAddPatrol: ["SkiResort.Hub.CARD_LINE[AddPatrol]", "Add a patrol."],
  cardAddGroomer: ["SkiResort.Hub.CARD_LINE[AddGroomer]", "Add a groomer."],
  cardAddPump: ["SkiResort.Hub.CARD_LINE[AddPump]", "Add a pump."],
  cardAddLine: ["SkiResort.Hub.CARD_LINE[AddLine]", "Add a bus line."],
  cardGuestsElsewhere: ["SkiResort.Hub.CARD_LINE[GuestsElsewhere]", "No guest arrives here."],
  cardSizeLowered: ["SkiResort.Hub.CARD_LINE[SizeLowered]", "The size fell with the lot."],
  cardNoFeeNow: ["SkiResort.Hub.CARD_LINE[NoFeeNow]", "Nothing now."],
  cardWhyKind: ["SkiResort.Hub.CARD_WHY[Kind]", "This kind cannot be a lodge."],
  cardWhyDamaged: ["SkiResort.Hub.CARD_WHY[Damaged]", "Destroyed or abandoned."],
  cardStop: ["SkiResort.Hub.CARD[Stop]", "Stop"],
  cardStopAgain: ["SkiResort.Hub.CARD[StopAgain]", "No money back. Sure?"],
  cardStopTip: ["SkiResort.Hub.CARD[StopTip]", "The building stays."],
  cardNoRestart: ["SkiResort.Hub.CARD[NoRestart]", "It cannot be used again."],
  cardUpkeep: ["SkiResort.Hub.CARD_ROW[Upkeep]", "Upkeep without wages"],
  mergeCardTier: ["SkiResort.Hub.MERGE_CARD[Tier]", "Size"],
  mergeCardMonthly: ["SkiResort.Hub.MERGE_CARD[Monthly]", "Monthly cost"],
  mergeCardStatus: ["SkiResort.Hub.MERGE_CARD[Status]", "Status"],
  mergeCardNoMoney: ["SkiResort.Hub.MERGE_CARD[NoMoney]", "Not enough money"],
  hotelsFold: ["SkiResort.Hub.HOTELS[Title]", "Hotels"],
  mergeStateCounted: ["SkiResort.Hub.MERGE_STATE[Counted]", "Counts as a lodge"],
  mergeStateNoArea: ["SkiResort.Hub.MERGE_STATE[NoArea]", "No ski area in range"],
  mergeStateTooFar: ["SkiResort.Hub.MERGE_STATE[TooFar]", "Too far from trails and lifts"],
  mergeStateAssetMissing: ["SkiResort.Hub.MERGE_STATE[AssetMissing]", "Asset changed"],
  mergeStateUnknown: ["SkiResort.Hub.MERGE_STATE[Unknown]", "Checking"],
  /* the tile's title, the offer card's title and its button; then the tile's tooltip and the legend of the outlines */
  mergeOverlay: ["SkiResort.Hub.MERGE_OVERLAY", "Use as lodge"],
  mergeTileFact: ["SkiResort.Hub.MERGE_TILE[Fact]", "A landmark or signature building near the trails can be a lodge. Nearby hotels belong anyway."],
  mergeTileArmed: ["SkiResort.Hub.MERGE_TILE[Armed]", "A click on an outlined building shows its use and cost"],
  // The Safety family's Signs tile
  liftPartsFact: ["SkiResort.Hub.LIFT_PARTS[Fact]", "One base or top station alone."],
  signsTool: ["SkiResort.Hub.SIGNS_TILE[Name]", "Hand-placed signs"],
  signsTileFact: ["SkiResort.Hub.SIGNS_TILE[Fact]", "Signs you place stay when a trail's own signs are off. Trail signs keep clear of them."],
  mergeLegendFits: ["SkiResort.Hub.MERGE_LEGEND[Fits]", "Fits"],
  mergeLegendHotel: ["SkiResort.Hub.MERGE_LEGEND[Hotel]", "Hotel"],
  mergeLegendTooSmall: ["SkiResort.Hub.MERGE_LEGEND[TooSmall]", "Too small"],

  resortPrev: ["SkiResort.Hub.RESORT_PREV", "Previous ski area"],
  resortNext: ["SkiResort.Hub.RESORT_NEXT", "Next ski area"],
  resortFly: ["SkiResort.Hub.RESORT_FLY", "Fly to the Welcome Sign"],
  /* the selector's caption, the open list's note, and an item's counts when both are 1 (the other forms: HUB_FMT) */
  resortCaption: ["SkiResort.Hub.RESORT_CAPTION", "Ski area"],
  areaAll: ["SkiResort.Hub.AREA_LIST[All]", "All ski areas"],
  areaNotOpen: ["SkiResort.Hub.AREA_LIST[NotOpen]", "Not open yet"],
  areaShow: ["SkiResort.Hub.AREA_LIST[Show]", "Show"],
  resortNew: ["SkiResort.Hub.RESORT_NEW", "New ski area"],   // the area list's last row, it places a Welcome Sign
  resortCountsOne: ["SkiResort.Hub.RESORT_COUNTS[One]", "1 trail · 1 lodge"],
  unlinkedEntry: ["SkiResort.Hub.UNLINKED_ENTRY", "Not linked to a ski area"],
  unlinkedHint: ["SkiResort.Hub.UNLINKED_HINT", "Out of range of every Welcome Sign (straight line, not roads)."],
  // the header's short form (the long entry cut in game at text scale 1). The area list and the header tooltip keep the long entry.
  unlinkedShort: ["SkiResort.Hub.UNLINKED_SHORT", "Not linked"],
  rename: ["SkiResort.Hub.RENAME", "Rename"],
  renameTip: ["SkiResort.Hub.RENAME_TIP", "An empty name restores the default."],
  runDelete: ["SkiResort.Hub.RUN_DELETE", "Delete this cat track"],
  runDeleteTip: ["SkiResort.Hub.RUN_DELETE_TIP", "The ground stays graded and the fee is not refunded."],
  runDeleteConfirm: ["SkiResort.Hub.RUN_DELETE_CONFIRM", "Click again to delete this cat track."],

  startTitle: ["SkiResort.Hub.START_TITLE", "Start a ski area"],
  placeSign: ["SkiResort.Hub.PLACE_SIGN", "Place Welcome Sign"],

  statusNoRuns: ["SkiResort.Hub.STATUS_NO_RUNS", "Closed"],
  statusUnlinked: ["SkiResort.Hub.STATUS_UNLINKED", "No Welcome Sign in range"],
  statusSettling: ["SkiResort.Hub.STATUS_SETTLING", "Snow and open trails show once time runs"],
  statusTipRule: ["SkiResort.Hub.STATUS_TIP_RULE", "<mark:open> Open: snow top to bottom and on 60% of the trail, then down to 40%. <mark:patchy> Patchy: in between. <mark:closed> Closed: below 40%."],
  statusTipEstimated: ["SkiResort.Hub.STATUS_TIP_ESTIMATED", "Some trails are estimated from the day's temperature until their snow can be measured."],
  statusTipGating: ["SkiResort.Hub.STATUS_TIP_GATING", "\"Trails need snow to open\" is off in Options, so every trail counts as open."],
  statusTipVisuals: ["SkiResort.Hub.STATUS_TIP_VISUALS", "Snow is hidden in your Gameplay settings. Trails still open and close on the snow the game keeps."],
  /* the hint slot at powder >= 0.5 (hubRules.statusHint) */
  powderDay: ["SkiResort.Hub.POWDER_DAY", "Powder day"],

  problemNone: ["SkiResort.Hub.PROBLEM[None]", "No problems"],
  problemUnlinked: ["SkiResort.Hub.PROBLEM[Unlinked]", "Out of range of every Welcome Sign"],
  problemNoLodge: ["SkiResort.Hub.PROBLEM[NoLodge]", "No lodge"],
  problemLodgesAllOff: ["SkiResort.Hub.PROBLEM[LodgesAllOff]", "All lodges deactivated"],
  problemNoRuns: ["SkiResort.Hub.PROBLEM[NoRuns]", "No trails yet"],
  problemSignNoRoad: ["SkiResort.Hub.PROBLEM[SignNoRoad]", "Welcome Sign: road required"],
  problemLodgeNoRoad: ["SkiResort.Hub.PROBLEM[LodgeNoRoad]", "Lodge or school not connected"],
  problemSkiDaysCannotReach: ["SkiResort.Hub.PROBLEM[SkiDaysCannotReach]", "Ski-day cars not arriving"],
  problemDepotNoRoad: ["SkiResort.Hub.PROBLEM[DepotNoRoad]", "Bus depot: road required"],
  problemTipDepotNoRoad: ["SkiResort.Hub.PROBLEM_TIP[DepotNoRoad]", "It has no road, so its buses cannot leave."],
  problemDepotNoLine: ["SkiResort.Hub.PROBLEM[DepotNoLine]", "Ski bus depot: no bus line serves a lodge"],
  problemTipDepotNoLine: ["SkiResort.Hub.PROBLEM_TIP[DepotNoLine]", "A line serves a lodge when it is complete, has buses, operates by day and stops near the lodge."],
  problemTipLodgeNoRoad: ["SkiResort.Hub.PROBLEM_TIP[LodgeNoRoad]", "Schools need a road. The A-Frame, Chalet and Grand need a road, or a cat track to a road lodge or bus depot."],
  /* the row shows only while the sign carries jobs (MountainJobsRules.SignNoRoadRow): no active road lodge in the area */
  problemTipSignNoRoad: ["SkiResort.Hub.PROBLEM_TIP[SignNoRoad]", "No active lodge with a road. The sign hosts the lift, Hut, Summit, patrol and off-road lodge jobs, so their staff come by road."],
  problemNoParkingNearLodge: ["SkiResort.Hub.PROBLEM[NoParkingNearLodge]", "Lodge without parking"],
  problemLodgeNotSlopeside: ["SkiResort.Hub.PROBLEM[LodgeNotSlopeside]", "Lodge is far from the trails"],
  problemSchoolNoGreenRun: ["SkiResort.Hub.PROBLEM[SchoolNoGreenRun]", "Ski school: no green trail or cat track"],
  /* the same row with detail 1: the school's runs exist, none is open */
  problemSchoolNoOpenRun: ["SkiResort.Hub.PROBLEM[SchoolNoGreenRun.Closed]", "Ski school: no open green trail or cat track"],
  problemNoLift: ["SkiResort.Hub.PROBLEM[NoLift]", "No lift yet"],
  problemTipLodgesAllOff: ["SkiResort.Hub.PROBLEM_TIP[LodgesAllOff]", "Deactivated lodges do not count."],
  problemTipLodgesSomeOff: ["SkiResort.Hub.PROBLEM_TIP[LodgesSomeOff]", "Deactivated lodges do not count in the lodge base."],
  problemTipEfficiency: ["SkiResort.Hub.PROBLEM_TIP[Efficiency]", "Sign and lodges blended. Causes costing 5% or more are listed below."],
  // The lift stops, serves no run, and is still billed (no "full": the NoOpenRun quarter can still apply). Power is the base
  // station's only.
  problemTipLiftNoPower: ["SkiResort.Hub.PROBLEM_TIP[LiftNoPower]", "No power at the base station: the lift stops. Upkeep is still charged."],
  problemTipLiftNoPowerRoad: ["SkiResort.Hub.PROBLEM_TIP[LiftNoPower.Road]", "Its road has no power."],
  problemTipLiftNoPowerWire: ["SkiResort.Hub.PROBLEM_TIP[LiftNoPower.Wire]", "Its wire brings too little."],
  problemTipLiftNoPowerNone: ["SkiResort.Hub.PROBLEM_TIP[LiftNoPower.None]", "It needs a road or a wire."],
  problemTipLiftNoPowerLower: ["SkiResort.Hub.PROBLEM_TIP[LiftNoPower.LowerLift]", "The lower lift feeds it."],
  problemTipLiftSectionMissing: ["SkiResort.Hub.PROBLEM_TIP[LiftSectionMissing]", "A section was removed or is being redrawn. Until the line is complete, the lift adds no points and pays a quarter of its upkeep."],
  problemTipLiftUnfinished: ["SkiResort.Hub.PROBLEM_TIP[LiftUnfinished]", "The line does not join a base station and a top station yet."],
  problemTipStations: ["SkiResort.Hub.PROBLEM_TIP[Stations]", "A station is placed, but no line joins it to its partner yet."],
  problemTipLiftChairsStopped: ["SkiResort.Hub.PROBLEM_TIP[LiftChairsStopped]", "Still scoring, but its chairs stopped. The mod log says why."],
  problemTipLiftNoRiders: ["SkiResort.Hub.PROBLEM_TIP[LiftNoRiders]", "Skiers come to a lift from a lodge near its base or a trail that ends there. Closed, it costs a tenth."],
  // the long-line row's tip: the fact (the same figure the rider rows show), then the one lever that the pace test confirms (PaceSimTests PD-6)
  problemTipLiftLongLine: ["SkiResort.Hub.PROBLEM_TIP[LiftLongLine]", "The line holds more skiers than a quarter of the lift's hourly capacity."],
  // C# HubProblemCode SkiingOff (detail = SKIING_OFF) and LiftOut
  problemSkiingOffForNow: ["SkiResort.Hub.PROBLEM[SkiingOffForNow]", "Skiing is off. It starts again in a few hours"],
  problemSkiingOff: ["SkiResort.Hub.PROBLEM[SkiingOff]", "Skiing is off until you load the city again"],
  problemTrailsOffForNow: ["SkiResort.Hub.PROBLEM[TrailsOffForNow]", "Nobody skis down. This starts again in a few hours"],
  problemTrailsOff: ["SkiResort.Hub.PROBLEM[TrailsOff]", "Nobody skis down until you load the city again"],
  problemTipSkiingOff: ["SkiResort.Hub.PROBLEM_TIP[SkiingOff]", "The mod had an error, so all skiers went home."],
  problemTipTrailsOff: ["SkiResort.Hub.PROBLEM_TIP[TrailsOff]", "The mod had an error, so guests go home from the top of the lifts."],
  problemTipLiftOut: ["SkiResort.Hub.PROBLEM_TIP[LiftOut]", "The mod had an error at this lift. The other lifts still take guests."],
  problemTipLiftLongLineLever: ["SkiResort.Hub.PROBLEM_TIP[LiftLongLine.Lever]", "To shorten the line, add a lift beside it."],
  problemTipRunsUnrateable: ["SkiResort.Hub.PROBLEM_TIP[RunsUnrateable]", "The outline is too large or too thin, or has no terrain under it. They add only a few points each."],
  problemTipRunsRating: ["SkiResort.Hub.PROBLEM_TIP[RunsRating]", "Trails are rated one at a time. A new trail adds 0 until rated. A reshaped trail keeps its last rating."],
  problemTipFreeLodges: ["SkiResort.Hub.PROBLEM_TIP[FreeLodges]", "Out of range of every Welcome Sign, so they add nothing."],
  problemTipSchoolsNotLinked: ["SkiResort.Hub.PROBLEM_TIP[SchoolsNotLinked]", "Out of range of every Welcome Sign, so they teach nobody."],
  problemSkiDaysOutOfTime: ["SkiResort.Hub.PROBLEM[SkiDaysOutOfTime]", "Guests not arriving in time"],
  problemTipSkiDaysOutOfTime: ["SkiResort.Hub.PROBLEM_TIP[SkiDaysOutOfTime]", "Many guests run out of time on the way, so fewer set out."],
  problemTipSkiDaysCannotReach: ["SkiResort.Hub.PROBLEM_TIP[SkiDaysCannotReach]", "Many recent car guests did not reach the lodge in time. Fewer are sent."],
  problemTipSkiDaysCannotReachNoRoute: ["SkiResort.Hub.PROBLEM_TIP[SkiDaysCannotReachNoRoute]", "Most recent car trips found no route to the lodge. Fewer are sent."],
  problemTipSkiDaysCannotReachStuck: ["SkiResort.Hub.PROBLEM_TIP[SkiDaysCannotReachStuck]", "Most recent car trips lost their route or got stuck on the way. Fewer are sent."],
  problemTipSkiDaysCannotReachNeverLeft: ["SkiResort.Hub.PROBLEM_TIP[SkiDaysCannotReachNeverLeft]", "Most recent car guests never left home. Fewer are sent."],
  problemTipSkiDaysCannotReachOutOfTime: ["SkiResort.Hub.PROBLEM_TIP[SkiDaysCannotReachOutOfTime]", "Most recent car trips were still on the way when their ski day ran out. Fewer are sent."],
  problemTipSkiDaysNoGuestsNear: ["SkiResort.Hub.PROBLEM_TIP[SkiDaysNoGuestsNear]", "Guests come from homes and hotels within the longest ski-day trip in Options."],
  problemTipMixedLiftTypes: ["SkiResort.Hub.PROBLEM_TIP[MixedLiftTypes]", "A line and its stations must be one lift type. Until then, the lift adds no points."],
  /* C# HubProblemCode LiftTrainLimit (LiftAlignMath.PoseTrain, relative to the mast). Conditions: a half past its 30 deg pitch
     limit (headed DQ / GD: head 20 + half 20), the halves past the 40 deg break, or a rope half past the carrier world-half
     clearance. Shown only. The lift is unchanged */
  /* the LiftLowSpan row's {CARRIERS} (pct 1 = cabins: gondola, tram) and its tip's {WHERE} when both ends are stations */
  carriersChairs: ["SkiResort.Hub.CARRIERS[Chairs]", "chairs"],
  carriersCabins: ["SkiResort.Hub.CARRIERS[Cabins]", "cabins"],
  carriersBars: ["SkiResort.Hub.CARRIERS[Bars]", "empty bars"],
  lowSpanStations: ["SkiResort.Hub.LOW_SPAN[Stations]", "Between the stations"],
  problemTipLiftTrainLimit: ["SkiResort.Hub.PROBLEM_TIP[LiftTrainLimit]", "Wheels tilt 30° beyond the tower's lean (detachables, gondolas 40°, tram saddles 60°) and fold 40° (trams 60°). Past that the rope leaves them."],
  /* C# HubProblemCode LiftBend (over LiftAlignMath.BendWarnDeg, 5 deg). Shown only. The lift is unchanged */
  problemTipLiftBend: ["SkiResort.Hub.PROBLEM_TIP[LiftBend]", "Past 5° at a tower the rope runs off the outer wheels. The lift still runs and scores."],
  problemTipSchoolNoGreenRun: ["SkiResort.Hub.PROBLEM_TIP[SchoolNoGreenRun]", "The ski school adds to the score only while at least one <icon:green> trail or cat track is <icon:openpatchy>."],
  pagePrev: ["SkiResort.Hub.PAGE_PREV", "Previous page"],
  pageNext: ["SkiResort.Hub.PAGE_NEXT", "Next page"],
  /* the pager's back button (bottom left, from page 2). The forward button names the next page (fit.tsx), "Next page" without a title */
  pageBack: ["SkiResort.Hub.PAGE_BACK", "Back"],
  /* the fixed short names of the parts of each paged view (PagePart markers, parts.tsx). The pager's
   forward button shows the name of the part the next page starts in. 1 to 3 words; no months, numbers or area names. */
  pageOverviewAttraction: ["SkiResort.Hub.PAGE_NAME[Overview.Attraction]", "Attraction"],
  pageOverviewTourism: ["SkiResort.Hub.PAGE_NAME[Overview.Tourism]", "Tourism"],
  pageOverviewMountain: ["SkiResort.Hub.PAGE_NAME[Overview.Mountain]", "Mountain"],
  pageGuestsMonth: ["SkiResort.Hub.PAGE_NAME[Guests.Month]", "Guests"],
  pageGuestsLodges: ["SkiResort.Hub.PAGE_NAME[Guests.Lodges]", "At the lodges"],
  pageGuestsTrips: ["SkiResort.Hub.PAGE_NAME[Guests.Trips]", "Ski-day trips"],
  pageGuestsTickets: ["SkiResort.Hub.PAGE_NAME[Guests.Tickets]", "Lift tickets"],
  pageGuestsParking: ["SkiResort.Hub.PAGE_NAME[Guests.Parking]", "Car spaces"],
  pageGuestsSeats: ["SkiResort.Hub.PAGE_NAME[Guests.Seats]", "Lodge seats"],
  pageMoneyPrices: ["SkiResort.Hub.PAGE_NAME[Money.Prices]", "Prices"],
  pageMoneyPass: ["SkiResort.Hub.PAGE_NAME[Money.Pass]", "Season pass"],
  pageMoneyIncome: ["SkiResort.Hub.PAGE_NAME[Money.Income]", "Income"],
  pageMoneyCosts: ["SkiResort.Hub.PAGE_NAME[Money.Costs]", "Running costs"],
  pageMoneyNet: ["SkiResort.Hub.PAGE_NAME[Money.Net]", "Net"],
  pageHistoryGuests: ["SkiResort.Hub.PAGE_NAME[History.Guests]", "Guests"],
  pageHistoryMoney: ["SkiResort.Hub.PAGE_NAME[History.Money]", "Income and costs"],
  pageHistoryAttraction: ["SkiResort.Hub.PAGE_NAME[History.Attraction]", "Attraction"],
  pageSeasonYear: ["SkiResort.Hub.PAGE_NAME[Season.Year]", "Year"],
  liftTool: ["SkiResort.Hub.LIFT_TOOL", "Lift tool"],

  tileAttraction: ["SkiResort.Hub.TILE[Attraction]", "Attraction"],
  tileRuns: ["SkiResort.Hub.TILE[Runs]", "Trails"],
  /* a sign's Runs tile ("2 / 3" counts the open runs). The Not linked tile keeps TILE[Runs] (a total) */
  tileRunsOpen: ["SkiResort.Hub.TILE[RunsOpen]", "Trails"],
  tileLifts: ["SkiResort.Hub.TILE[Lifts]", "Lifts"],
  tileGuests: ["SkiResort.Hub.TILE[Guests]", "Guests"],
  tileMoney: ["SkiResort.Hub.TILE[Money]", "Finances"],
  tileTipAttraction: ["SkiResort.Hub.TILE_TIP[Attraction]", "The game's Tourist Appeal scale: a park is about 10, a landmark about 120. Maximum 300."],
  tileTipHeld: ["SkiResort.Hub.TILE_TIP_HELD", "Checking trails and snow after loading. The game keeps the saved score meanwhile."],
  tileTipRuns: ["SkiResort.Hub.TILE_TIP[Runs]", "Trails fully open now, out of all trails in this ski area."],
  tileTipLifts: ["SkiResort.Hub.TILE_TIP[Lifts]", "Open lifts of all lifts drawn, unfinished included. No power: the lift stops and adds nothing."],
  tileTipSinceLoad: ["SkiResort.Hub.TILE_TIP_SINCE_LOAD", "Counted since you loaded the city."],
  tileTipMoney: ["SkiResort.Hub.TILE_TIP[Money]", "Income minus lifts, trails, buildings and wages, this month so far. Same as Net in Finances."],
  tileTipEst: ["SkiResort.Hub.TILE_TIP_EST", "≈ Some income or costs are not counted yet. They show as 0."],
  tileTipEstBuildings: ["SkiResort.Hub.TILE_TIP_EST_BUILDINGS", "≈ The game's bill for buildings and wages is not known yet."],

  receiptLodgeBase: ["SkiResort.Hub.RECEIPT[LodgeBase]", "Lodge base"],
  receiptLodgeBaseHalf: ["SkiResort.Hub.RECEIPT[LodgeBaseHalf]", "Lodge base in summer"],
  /* the off-season lodge base (a quarter of the winter value), named by its season */
  receiptLodgeBaseSpring: ["SkiResort.Hub.RECEIPT[LodgeBaseSpring]", "Lodge base in spring"],
  receiptLodgeBaseFall: ["SkiResort.Hub.RECEIPT[LodgeBaseFall]", "Lodge base in the fall"],
  receiptLodgeBaseQuiet: ["SkiResort.Hub.RECEIPT[LodgeBaseQuiet]", "Lodge base in summer, no sightseeing"],
  receiptLodgeBaseTrailsClosed: ["SkiResort.Hub.RECEIPT[LodgeBaseTrailsClosed]", "Lodge base, trails closed"],
  receiptLodgeBaseNone: ["SkiResort.Hub.RECEIPT[LodgeBaseNone]", "Lodge base, no lodge"],
  /* every lodge is closed for the off-season (live.lodgesOffSeason > 0 and none active) */
  receiptLodgeBaseClosed: ["SkiResort.Hub.RECEIPT[LodgeBaseClosed]", "Lodge base, lodges closed"],
  receiptTipLodgeBase: ["SkiResort.Hub.RECEIPT_TIP[LodgeBase]", "To raise it, build a better lodge. Other lodges add up to 24. Trails closed: half with a summer lift running, else a quarter."],
  receiptTerrain: ["SkiResort.Hub.RECEIPT[Terrain]", "Trails, lifts and school"],
  receiptTerrainParks: ["SkiResort.Hub.RECEIPT[TerrainParks]", "Trails, lifts, school and parks"],
  receiptTipRuns: ["SkiResort.Hub.RECEIPT_TIP[Runs]", "To raise it, draw bigger or harder trails. A trail scores in full only with snow and a lift."],
  receiptTipLifts: ["SkiResort.Hub.RECEIPT_TIP[Lifts]", "Points per complete, powered lift: fixed-grip 6, detachable 15, gondola 25, tram 30."],
  /* the Lifts row's line while only a sightseeing tram scores (hubRules.liftsSightseeing): the row's number next to a Lifts tile at 0 open */
  receiptTipLiftsTBar: ["SkiResort.Hub.RECEIPT_TIP[LiftsTBar]", "A T-bar adds 3."],   // drawn while C# offers the T-bar
  receiptTipLiftsSightseeing: ["SkiResort.Hub.RECEIPT_TIP[LiftsSightseeing]", "Trams count in full for sightseeing, also outside their hours."],
  /* the school's line of the RECEIPT_PARTS tooltip (shown while ResortLive.schoolValue > 0) */
  receiptTipSchool: ["SkiResort.Hub.RECEIPT_TIP[School]", "To add 12, build a ski school and have a <icon:green> trail or cat track <icon:openpatchy>."],
  receiptTipVariety: ["SkiResort.Hub.RECEIPT_TIP[Variety]", "To get +15%, have a <icon:green>, a <icon:blue> and a <icon:black> or <icon:dblack> trail <icon:openpatchy> at once."],
  /*
   * each term of the "Runs, lifts and school" section is its own labeled row. The full equation is the section header's tooltip
   * (RECEIPT_PARTS[_SCHOOL] + RECEIPT_ROOT)
   */
  receiptRowRuns: ["SkiResort.Hub.RECEIPT_ROW[Runs]", "Trails"],
  receiptRowLifts: ["SkiResort.Hub.RECEIPT_ROW[Lifts]", "Lifts"],
  receiptRowSchool: ["SkiResort.Hub.RECEIPT_ROW[School]", "Ski school"],
  /* the terrain park term (shown while ResortLive.parkValue > 0) */
  receiptRowParks: ["SkiResort.Hub.RECEIPT_ROW[Parks]", "Terrain parks"],
  receiptTipParks: ["SkiResort.Hub.RECEIPT_TIP[Parks]", "To raise it, build a large kicker, a halfpipe or another park. The best park adds 8 to 16, each other 4, up to 24."],
  receiptRowVariety: ["SkiResort.Hub.RECEIPT_ROW[Variety]", "Variety"],
  receiptRowVertical: ["SkiResort.Hub.RECEIPT_ROW[Vertical]", "Vertical"],
  /* the terms' sum, then what it adds after diminishing returns (the fold's own total) */
  receiptRowSum: ["SkiResort.Hub.RECEIPT_ROW[Sum]", "Sum"],
  receiptRowDiminishing: ["SkiResort.Hub.RECEIPT_ROW[Diminishing]", "Diminishing returns"],
  /*
   * a row whose 0 has a cause says it with the warning glyph instead of a tooltip sentence (hubRules.schoolState: no school at
   * all, or a school but no green run counts)
   */
  noSchool: ["SkiResort.Hub.NO_SCHOOL", "No ski school"],
  schoolNoGreen: ["SkiResort.Hub.SCHOOL_NO_GREEN", "No green trail or cat track"],
  /* the school's runs exist, none is open (hubRules.schoolState "noOpenGreen") */
  schoolNoOpenGreen: ["SkiResort.Hub.SCHOOL_NO_OPEN_GREEN", "No open green trail or cat track"],
  /* a school that is built but adds 0 says why (hubRules.schoolState "off" / "waiting") */
  schoolOff: ["SkiResort.Hub.SCHOOL_OFF", "School deactivated"],
  schoolWaiting: ["SkiResort.Hub.SCHOOL_WAITING", "No trail open yet"],
  /* the resort closed the school for the off-season (hubRules.schoolState "closed") */
  schoolClosed: ["SkiResort.Hub.SCHOOL_CLOSED", "Closed: off-season"],
  /* the same in a winter with no open trail (hubRules.closedWhy "noTrail") and while the old runs wait (closedWhy "convert") */
  schoolClosedNoTrail: ["SkiResort.Hub.SCHOOL_CLOSED[NoTrail]", "Closed: waiting for snow"],
  schoolClosedConvert: ["SkiResort.Hub.CONVERT_LINE[SchoolClosed]", "Closed: old runs wait"],
  /* the Lifts receipt's Not counted part for the lifts held while the old runs wait (hubRules.liftsSeasonKey "convert") */
  liftsMissingConvert: ["SkiResort.Hub.CONVERT_LINE[LiftsHeld]", "old runs wait"],
  receiptOpenNone: ["SkiResort.Hub.RECEIPT_OPEN_NONE", "Trails open now: –"],
  receiptEfficiency: ["SkiResort.Hub.RECEIPT[Efficiency]", "Efficiency"],
  receiptTipEfficiency: ["SkiResort.Hub.RECEIPT_TIP[Efficiency]", "To raise it, give the Welcome Sign and its lodges staff, power, water, garbage pickup and budget. A one-day average, from 25% to 100%."],
  receiptResult: ["SkiResort.Hub.RECEIPT[Result]", "Attraction"],
  receiptResultNoLodge: ["SkiResort.Hub.RECEIPT[ResultNoLodge]", "Attraction, no lodge"],
  receiptTipResult: ["SkiResort.Hub.RECEIPT_TIP[Result]", "Up to 300. A lodge's own info panel shows 0: it does not show this score."],
  /* icon scheme: each icon's word (the word form of <icon:NAME>, hubIcons.ts HUB_ICON) */
  iconGreen: ["SkiResort.Hub.ICON[green]", "green"],
  iconBlue: ["SkiResort.Hub.ICON[blue]", "blue"],
  iconBlack: ["SkiResort.Hub.ICON[black]", "black"],
  iconDblack: ["SkiResort.Hub.ICON[dblack]", "double-black"],
  iconOpen: ["SkiResort.Hub.ICON[open]", "open"],
  iconPatchy: ["SkiResort.Hub.ICON[patchy]", "patchy"],
  iconClosed: ["SkiResort.Hub.ICON[closed]", "closed"],
  iconOpenpatchy: ["SkiResort.Hub.ICON[openpatchy]", "open or patchy"],
  iconSchool: ["SkiResort.Hub.ICON[school]", "ski school"],
  iconLift: ["SkiResort.Hub.ICON[lift]", "lift"],
  iconPower: ["SkiResort.Hub.ICON[power]", "power"],
  iconSnow: ["SkiResort.Hub.ICON[snow]", "snow"],
  /* the receipt's missing lines: one line per row, at most 10 words with all its parts (gate T18.5) */
  receiptMissingVariety: ["SkiResort.Hub.RECEIPT_MISSING[Variety]", "Missing:"],
  varietyNeedGreen: ["SkiResort.Hub.RECEIPT_MISSING[Variety.Green]", "<icon:green> trail"],
  varietyNeedBlue: ["SkiResort.Hub.RECEIPT_MISSING[Variety.Blue]", "<icon:blue> trail"],
  varietyNeedBlack: ["SkiResort.Hub.RECEIPT_MISSING[Variety.Black]", "<icon:black> or <icon:dblack> trail"],
  /* the same needs while such runs exist and none is open (hubRules.varietyClosed) */
  varietyNeedGreenOpen: ["SkiResort.Hub.RECEIPT_MISSING[Variety.GreenOpen]", "open <icon:green> trail"],
  varietyNeedBlueOpen: ["SkiResort.Hub.RECEIPT_MISSING[Variety.BlueOpen]", "open <icon:blue> trail"],
  varietyNeedBlackOpen: ["SkiResort.Hub.RECEIPT_MISSING[Variety.BlackOpen]", "open <icon:black> or <icon:dblack> trail"],
  receiptMissingSchoolNone: ["SkiResort.Hub.RECEIPT_MISSING[SchoolNone]", "Missing: an active <icon:school>"],
  receiptMissingSchoolGreen: ["SkiResort.Hub.RECEIPT_MISSING[SchoolGreen]", "Missing: a <icon:green> trail or cat track that is <icon:openpatchy>"],
  receiptMissingSchoolWaiting: ["SkiResort.Hub.RECEIPT_MISSING[SchoolWaiting]", "No trail is <icon:openpatchy>"],
  receiptMissingRuns: ["SkiResort.Hub.RECEIPT_MISSING[Runs]", "Not in full:"],
  receiptMissingLifts: ["SkiResort.Hub.RECEIPT_MISSING[Lifts]", "Not counted:"],
  receiptMissingEfficiency: ["SkiResort.Hub.RECEIPT_MISSING[Efficiency]", "Held at the 25% floor"],
  /* the lever line of the Vertical row, and each receipt row's line at its maximum (hubRules.receiptMaxed) */
  receiptTipVerticalLever: ["SkiResort.Hub.RECEIPT_TIP[VerticalLever]", "To raise it, draw trails lower or higher on the mountain."],
  receiptMaxLodgeBase: ["SkiResort.Hub.RECEIPT_TIP_MAX[LodgeBase]", "The lodge base is at its maximum. About half while every trail is closed."],
  receiptMaxVariety: ["SkiResort.Hub.RECEIPT_TIP_MAX[Variety]", "Variety is at its maximum: +15%."],
  receiptMaxVertical: ["SkiResort.Hub.RECEIPT_TIP_MAX[Vertical]", "The vertical bonus is at its maximum."],
  receiptMaxSchool: ["SkiResort.Hub.RECEIPT_TIP_MAX[School]", "The ski school adds its full 12."],
  receiptTipParkLift: ["SkiResort.Hub.RECEIPT_TIP[ParkLift]", "A T-bar serves a park here: +4."],
  receiptMaxParks: ["SkiResort.Hub.RECEIPT_TIP_MAX[Parks]", "Terrain parks add their full 24."],
  receiptMaxEfficiency: ["SkiResort.Hub.RECEIPT_TIP_MAX[Efficiency]", "Efficiency is at its maximum."],
  detailShare: ["SkiResort.Hub.DETAIL[Share]", "Share of city tourism"],
  shareTip: ["SkiResort.Hub.SHARE_TIP", "The game squares each score: 100 draws four times as much as 50."],
  sectionMountain: ["SkiResort.Hub.SECTION[Mountain]", "Mountain"],
  difficulty: ["SkiResort.Hub.DIFFICULTY", "Difficulty"],
  pending: ["SkiResort.Hub.PENDING", "Being rated"],
  unrateable: ["SkiResort.Hub.UNRATEABLE", "Cannot be rated: outline too large or too thin, or no terrain under it"],
  /* the Mountain header's value (hubfix): the label in the dim color, then the height as its own number (no placeholder) */
  mountainVerticalLabel: ["SkiResort.Hub.MOUNTAIN[VerticalLabel]", "Vertical drop:"],
  mountainTipVertical: ["SkiResort.Hub.MOUNTAIN_TIP[Vertical]", "From the lowest trail bottom to the highest trail top, closed trails too."],
  area: ["SkiResort.Hub.AREA", "Skiable area"],
  areaTip: ["SkiResort.Hub.AREA_TIP", "The area of all trails, measured flat on the map, not along the slope."],
  // Snow is always two numbers: depth in cm and run coverage in %. "≈" marks an estimate. tools/test-hub-rules.js T18 guards it.
  // the area row (and the status tooltip, History) is the mean over the trail area; the trail detail's is that trail's mean; the snow report's "Snow depth" is the map at the summit and base
  mountainSnowDepth: ["SkiResort.Hub.MOUNTAIN[SnowDepth]", "Average trail depth"],
  mountainRunSnowDepth: ["SkiResort.Hub.MOUNTAIN[RunSnowDepth]", "Average depth"],
  mountainSnowCover: ["SkiResort.Hub.MOUNTAIN[SnowCover]", "Trail coverage"],
  /* the Mountain fold's fact sheet (hubRules.mountainFacts) */
  mountainRuns: ["SkiResort.Hub.MOUNTAIN[Runs]", "Trails"],
  mountainTipRuns: ["SkiResort.Hub.MOUNTAIN_TIP[Runs]", "Open or closed, without cat tracks."],
  mountainLongest: ["SkiResort.Hub.MOUNTAIN[Longest]", "Longest trail"],
  mountainTipLongest: ["SkiResort.Hub.MOUNTAIN_TIP[Longest]", "Measured flat on the map, not along the slope."],
  mountainLifts: ["SkiResort.Hub.MOUNTAIN[Lifts]", "Lifts"],
  mountainTipLifts: ["SkiResort.Hub.MOUNTAIN_TIP[Lifts]", "Complete lifts, by type."],
  mountainCapacity: ["SkiResort.Hub.MOUNTAIN[Capacity]", "Uphill capacity"],
  mountainSnowmaking: ["SkiResort.Hub.MOUNTAIN[Snowmaking]", "Snowmaking"],
  mountainNight: ["SkiResort.Hub.MOUNTAIN[Night]", "Lit trails"],
  mountainTipSnow: ["SkiResort.Hub.MOUNTAIN_TIP[Snow]", "Share of the trail area with enough snow to ski. Opening a trail takes deeper snow than keeping it open."],
  unlinkedNote: ["SkiResort.Hub.UNLINKED_NOTE", "These trails and lifts belong to no ski area, so they score nothing and draw no guests."],

  treeTool: ["SkiResort.Hub.TREE_TOOL", "Tree tool"],
  treeToolTip: ["SkiResort.Hub.TREE_TOOL_TIP", "Plans trees on and around trails."],
  treesApplyTo: ["SkiResort.Hub.TREES_APPLY_TO", "Apply to"],
  treesUnavailable: ["SkiResort.Hub.TREES_UNAVAILABLE", "The tree tool is not available right now."],
  gladeLevel: ["SkiResort.GladeTooltip.LEVEL", "Tree density (1-8)"],
  gladeTargetInterior: ["SkiResort.GladeTooltip.TARGET[Interior]", "Trail interior"],
  gladeTargetTreeLine: ["SkiResort.GladeTooltip.TARGET[TreeLine]", "Tree line"],
  pisteMap: ["SkiResort.Hub.PISTE_MAP", "Ground colors"],
  pisteMapTip: ["SkiResort.Hub.PISTE_MAP_TIP", "Natural: dashed. Too flat: gray. Cannot be rated: orange."],
  colLift: ["SkiResort.Hub.COL_LIFT", "Lift"],
  colLiftTip: ["SkiResort.Hub.COL_LIFT_TIP", "↑: a running lift reaches the top of this trail."],
  colLength: ["SkiResort.Hub.COL_LENGTH", "Length"],
  colDrop: ["SkiResort.Hub.COL_DROP", "Drop"],
  colArea: ["SkiResort.Hub.COL_AREA", "Area"],
  colLengthTip: ["SkiResort.Hub.COL_LENGTH_TIP", "Horizontal length, estimated from the outline."],
  colDropTip: ["SkiResort.Hub.COL_DROP_TIP", "Lowest to highest point of the outline, approximate."],
  runsEmpty: ["SkiResort.Hub.RUNS_EMPTY", "No trails yet."],
  /* the Runs view's note while the game's Options > Gameplay > Snow visuals is off (CityStats.snowVisualsOff): the runs draw almost no snow */
  runsNoteSnowVisuals: ["SkiResort.Hub.RUNS_NOTE_SNOW_VISUALS", "Snow visuals are off in Options: trails work, but show no snow."],
  runEstimated: ["SkiResort.Hub.RUN_ESTIMATED", "Estimated from the day's temperature."],
  /* the run tooltip's state line while the snow is estimated: no share, nothing was read (RunList.tsx runTip) */
  runOpenEstOpen: ["SkiResort.Hub.RUN_OPEN_EST[Open]", "Open, estimated from the day's temperature"],
  runOpenEstPartly: ["SkiResort.Hub.RUN_OPEN_EST[Partly]", "Patchy, estimated from the day's temperature"],
  runOpenEstClosed: ["SkiResort.Hub.RUN_OPEN_EST[Closed]", "Closed, estimated from the day's temperature"],
  /* the run tooltip's snow-gun line by RUN_GUN_WHY (the depth line is HUB_FMT.snowDepth / snowDepthIn) */
  runGunsMaking: ["SkiResort.Hub.RUN_GUNS[Making]", "Snow guns: making snow now"],
  runGapBottom: ["SkiResort.Hub.RUN_GAP[Bottom]", "The snow is too thin at the bottom."],
  runGapPartway: ["SkiResort.Hub.RUN_GAP[Partway]", "The snow is too thin partway down."],
  runGunsDepth: ["SkiResort.Hub.RUN_GUNS[DepthReached]", "Snow guns off: the snow is deep enough"],
  runGunsWarm: ["SkiResort.Hub.RUN_GUNS[TooWarm]", "Snow guns off: too warm"],
  runGunsSeason: ["SkiResort.Hub.RUN_GUNS[OutOfSeason]", "Snow guns off: out of season"],
  runGunsWaiting: ["SkiResort.Hub.RUN_GUNS[Waiting]", "Snow guns: off until the trail's snow is first read"],
  runGunsHeld: ["SkiResort.Hub.RUN_GUNS[Held]", "Snow guns off: too warm, but the made snow still holds"],
  runGunsNoHouse: ["SkiResort.Hub.RUN_GUNS[NoPumpHouse]", "Snow guns off: no pump house in this ski area"],
  runGunsHouseOff: ["SkiResort.Hub.RUN_GUNS[PumpHouseOff]", "Snow guns off: the pump house is deactivated"],
  /* a row toggle that is on but idle off-season (RunList rowToggles) */
  runLightsSeason: ["SkiResort.Hub.RUN_LIGHTS[OutOfSeason]", "Lights off: out of season"],
  runGroomedSeason: ["SkiResort.Hub.RUN_GROOMED[OutOfSeason]", "No grooming: out of season"],
  /* the trail's groomer line by RUN_GROOM_WHY (the partly line is in HUB_FMT) */
  runGroomNoShed: ["SkiResort.Hub.RUN_GROOMED[NoShed]", "Not groomed: no grooming shed in this ski area"],
  runGroomShedOff: ["SkiResort.Hub.RUN_GROOMED[ShedOff]", "Not groomed: the grooming shed is deactivated"],
  runGroomNoGroomer: ["SkiResort.Hub.RUN_GROOMED[NoGroomer]", "Not groomed: no groomer free"],
  runOpenGating: ["SkiResort.Hub.RUN_OPEN_GATING", "Counts as open: \"Trails need snow to open\" is off in Options."],
  runOpenNone: ["SkiResort.Hub.RUN_OPEN_NONE", "Not linked: no open or closed state."],
  /* a trail without lights on a day the sun does not rise (hubRules.trailNightMin -1) */
  runOpenNoDaylight: ["SkiResort.Hub.RUN_OPEN_NO_DAYLIGHT", "Closed: no daylight"],
  /* a closed trail out of the season (hubRules.closedTrailsStay): no share or morning check applies (RunList trailState) */
  runOpenSeason: ["SkiResort.Hub.RUN_OPEN_SEASON", "Closed: off-season"],
  runServedAnon: ["SkiResort.Hub.RUN_SERVED_ANON", "A running lift reaches its top."],
  runEndNowhere: ["SkiResort.Hub.RUN_END_NOWHERE", "Leads to no lift, even through other trails. Skiers who finish it go home."],
  runTypeNote: ["SkiResort.Hub.RUN_TYPE_NOTE", "To count this trail in full, groom it."],
  runCost: ["SkiResort.Hub.RUN_COST", "Upkeep"],
  /* the Runs view's prop rows (RunPropControls.tsx) */
  runPropsGuns: ["SkiResort.Hub.RUN_PROPS_GUNS", "Snowmaking"],   // the word players search for, in the dock and the Trails view
  runPropsLights: ["SkiResort.Hub.RUN_PROPS_LIGHTS", "Night lights"],   // the dock's word, the same in the Trails view
  runPropsOff: ["SkiResort.Hub.RUN_PROPS_OFF", "Off"],
  /* a cat track: its guns at Off also stop its snowmaking bill and its made snow (see SkiRunPropSystem.CatTrackGunsOn) */
  /* the Groomed row (a re-emit) */
  runPropsGroomed: ["SkiResort.Hub.RUN_PROPS_GROOMED", "Groomed"],
  runPropsOn: ["SkiResort.Hub.RUN_PROPS_ON", "On"],
  runPropsGroomedTip: ["SkiResort.Hub.RUN_PROPS_GROOMED_TIP", "Counts in full and can carry snow guns and lights. Off: no upkeep, natural snow only."],
  runPropsNeedsGroomed: ["SkiResort.Hub.RUN_PROPS_NEEDS_GROOMED", "Snow guns and lights need a groomed trail."],
  /* the slider tooltips, one idea per line */
  runPropsSpacingTip: ["SkiResort.Hub.RUN_PROPS_TIP[Spacing]", "Spacing on the trail's edge."],
  runPropsSpacingTipCatTrack: ["SkiResort.Hub.RUN_PROPS_TIP[SpacingCatTrack]", "Spacing on the track's edge."],
  dockGunsWhy: ["SkiResort.Hub.DOCK_GUNS[Why]", "On by itself where the ski area has a pump house."],
  runPropsGunsOff: ["SkiResort.Hub.RUN_PROPS_TIP[GunsOff]", "Off: no made snow, no upkeep."],
  runPropsGunsCatTrack: ["SkiResort.Hub.RUN_PROPS_TIP[GunsCatTrack]", "Its snow counts but is not drawn."],
  runPropsGunsOffCatTrack: ["SkiResort.Hub.RUN_PROPS_TIP[GunsOffCatTrack]", "Off: no upkeep, and the snow melts."],
  runPropsLightsEvening: ["SkiResort.Hub.RUN_PROPS_TIP[LightsEvening]", "Unlit trails close at sunset, lit trails at 22:00."],
  runPropsLightsOff: ["SkiResort.Hub.RUN_PROPS_TIP[LightsOff]", "Off: no lighting upkeep."],
  runPropsLightsCatTrack: ["SkiResort.Hub.RUN_PROPS_TIP[LightsCatTrack]", "Upkeep in the snow season only."],
  runPropsFeeFirst: ["SkiResort.Hub.RUN_PROPS_TIP[FeeFirst]", "First time on: a one-time fee by trail area."],
  runPropsFeePaid: ["SkiResort.Hub.RUN_PROPS_TIP[FeePaid]", "Fee paid: on again costs nothing."],
  // the destination pass and pass sale tooltip lines
  moneyDestTipFee: ["SkiResort.Hub.MONEY_DEST_TIP[Fee]", "Day fee: a quarter of the pass price, at most 80% of the lift ticket."],
  moneyDestTipShare: ["SkiResort.Hub.MONEY_DEST_TIP[Share]", "Fewer tourists hold one while the pass or its day fee is dear."],
  moneyDestTipRaise: ["SkiResort.Hub.MONEY_DEST_TIP[Raise]", "To raise destination fees, raise the pass price."],
  moneyDestTipFull: ["SkiResort.Hub.MONEY_DEST_TIP[Full]", "To raise destination fees, raise the lift ticket."],
  /* what sets the pass limit (ResortLive.passLimitBy), with the one thing that raises it */
  moneySaleTipTrails: ["SkiResort.Hub.MONEY_SALE_TIP[Trails]", "The trails set this limit. To raise it, add trails."],
  moneySaleTipLodges: ["SkiResort.Hub.MONEY_SALE_TIP[Lodges]", "The lodges set this limit. To raise it, add lodges."],
  moneySaleTipLifts: ["SkiResort.Hub.MONEY_SALE_TIP[Lifts]", "The lifts set this limit. To raise it, add lifts."],
  moneySaleTipMade: ["SkiResort.Hub.MONEY_SALE_TIP[Made]", "The limit is the room for guests on one full day, less the buyers the early price puts off."],
  moneySaleTip: ["SkiResort.Hub.MONEY_SALE_TIP", "Each household buys at its own time, most early."],
  moneyPassTipLocked: ["SkiResort.Hub.MONEY_PASS_TIP[Locked]", "Price locked at the sale."],
  moneyPassTipResidents: ["SkiResort.Hub.MONEY_PASS_TIP[Residents]", "Only residents buy it."],
  // the demand of a price in plain words (hubRules.demandWord bands): the guests a ticket price turns away, the
  // households a pass price puts off. The price tip lines without a placeholder follow.
  guestsWordUnaffected: ["SkiResort.Hub.GUESTS_WORD[unaffected]", "no guests turned away"],
  guestsWordHigh: ["SkiResort.Hub.GUESTS_WORD[high]", "a few guests turned away"],
  guestsWordFair: ["SkiResort.Hub.GUESTS_WORD[fair]", "some guests turned away"],
  guestsWordLow: ["SkiResort.Hub.GUESTS_WORD[low]", "many guests turned away"],
  guestsWordVeryLow: ["SkiResort.Hub.GUESTS_WORD[veryLow]", "most guests turned away"],
  buyersWordUnaffected: ["SkiResort.Hub.BUYERS_WORD[unaffected]", "no buyers put off"],
  buyersWordHigh: ["SkiResort.Hub.BUYERS_WORD[high]", "a few buyers put off"],
  buyersWordFair: ["SkiResort.Hub.BUYERS_WORD[fair]", "some buyers put off"],
  buyersWordLow: ["SkiResort.Hub.BUYERS_WORD[low]", "many buyers put off"],
  buyersWordVeryLow: ["SkiResort.Hub.BUYERS_WORD[veryLow]", "most buyers put off"],
  moneyPriceLineOff: ["SkiResort.Hub.MONEY_PRICE_LINE[Off]", "Lift tickets off · no ticket income"],
  moneySaleNone: ["SkiResort.Hub.MONEY_SALE_LINE[None]", "No pass sales yet"],
  // every lift was kept closed for a full day (hubRules.passesNoLift)
  moneySaleNoLift: ["SkiResort.Hub.MONEY_SALE_LINE[NoLift]", "None for sale: every lift closed for a full day"],
  moneySaleTicketsOff: ["SkiResort.Hub.MONEY_SALE_LINE[TicketsOff]", "No pass sales while lift tickets are off"],
  moneyRiseNone: ["SkiResort.Hub.MONEY_RISE_LINE[None]", "No price rise"],
  // the month strip legend (MoneyView MonthStrip)
  moneyLegendSale: ["SkiResort.Hub.MONEY_LEGEND[Sale]", "On sale"],
  moneyLegendRise: ["SkiResort.Hub.MONEY_LEGEND[Rise]", "Price rise"],
  moneyLegendWinter: ["SkiResort.Hub.MONEY_LEGEND[Winter]", "Winter"],
  moneyLegendNow: ["SkiResort.Hub.MONEY_LEGEND[Now]", "Now"],
  moneyPriceTipPasses: ["SkiResort.Hub.MONEY_PRICE_TIP[Passes]", "Pass holders always come."],
  // lever lines ("To <goal>, <action>.", no amounts; "at its maximum" when maxed)
  moneyPriceTipAttraction: ["SkiResort.Hub.MONEY_PRICE_TIP[Attraction]", "To charge more, raise the attraction. It counts from 100 to 300."],
  moneyPriceTipLodges: ["SkiResort.Hub.MONEY_PRICE_TIP[Lodges]", "To charge more, build better lodges."],
  moneyPriceTipMax: ["SkiResort.Hub.MONEY_PRICE_TIP[Max]", "Guests accept the top prices here."],
  moneyPassTipLower: ["SkiResort.Hub.MONEY_PASS_TIP[Lower]", "To sell more passes, lower the pass price."],
  moneyPassTipRaise: ["SkiResort.Hub.MONEY_PASS_TIP[Raise]", "To earn more from passes, raise the pass price."],
  /* per-area prices. The ticket line's tooltip says whose price it is; the pass block's says when a change applies
   and where the area's passes are good. The month strip's tooltip says what its colors mean. The two buttons show only while the area
   has its own value: drawn always, live only then (no row comes or goes under the pointer). */
  moneyPriceTipOwn: ["SkiResort.Hub.MONEY_PRICE_TIP[Own]", "This area has its own ticket price."],
  moneyPriceTipDefault: ["SkiResort.Hub.MONEY_PRICE_TIP[Default]", "This area uses the ticket price from the Options."],
  moneyUseDefaultTicket: ["SkiResort.Hub.MONEY_USE_DEFAULT[Ticket]", "Use the default ticket price"],
  moneyUseAutoTicket: ["SkiResort.Hub.MONEY_USE_DEFAULT[AutoTicket]", "Use the automatic ticket price"],
  moneyTicketName: ["SkiResort.Hub.MONEY_TICKET_NAME", "Ticket"],
  moneyTicketNameAuto: ["SkiResort.Hub.MONEY_TICKET_NAME[Auto]", "Automatic ticket"],
  moneyUseDefaultPass: ["SkiResort.Hub.MONEY_USE_DEFAULT[Pass]", "Use the default pass plan"],
  // the area's lesson price (LessonPrice.tsx)
  moneyUseDefaultLesson: ["SkiResort.Hub.MONEY_USE_DEFAULT[Lesson]", "Use the default lesson price"],
  moneyLessonLineOff: ["SkiResort.Hub.MONEY_LESSON_LINE[Off]", "Lessons off"],
  moneyLessonMore: ["SkiResort.Hub.MONEY_LESSON_LINE[More]", "more buyers than usual"],
  moneyLessonTipOwn: ["SkiResort.Hub.MONEY_LESSON_TIP[Own]", "This area has its own lesson price."],
  moneyLessonTipDefault: ["SkiResort.Hub.MONEY_LESSON_TIP[Default]", "The default lesson price follows the lift ticket price."],
  moneyLessonTipOff: ["SkiResort.Hub.MONEY_LESSON_TIP[Off]", "Lessons need lift tickets, and a lesson share above 0 (advanced Options)."],
  moneyPassTipAuto: ["SkiResort.Hub.MONEY_PASS_TIP[Auto]", "To set your own price, move the slider."],
  moneyPassTipSeason: ["SkiResort.Hub.MONEY_PASS_TIP[Season]", "Changes apply from the next season."],
  moneyPassTipPool: ["SkiResort.Hub.MONEY_PASS_TIP[Pool]", "Good at each default-plan area that costs at most a quarter more, or only here if a nearer one was sold out."],
  moneyPriceTipWaits: ["SkiResort.Hub.MONEY_PRICE_TIP[Waits]", "Automatic from the next season: this season's passes are on sale."],
  moneyPassTipOwnPlan: ["SkiResort.Hub.MONEY_PASS_TIP[OwnPlan]", "This area's passes are good only here."],
  moneyMonthsTip: ["SkiResort.Hub.MONEY_MONTHS_TIP", "Green months are on sale. Amber months start a price rise. Underlined months are winter."],
  moneyMonthsTipRun: ["SkiResort.Hub.MONEY_MONTHS_TIP[Run]", "Sale months follow each other, with at most 3 price rises."],
  cruxPitch: ["SkiResort.Tooltip.CRUX_PITCH", "Hardest unavoidable pitch"],
  steepestPatch: ["SkiResort.Tooltip.STEEPEST_PATCH", "Steepest patch (avoidable)"],

  liftsEmpty: ["SkiResort.Hub.LIFTS_EMPTY", "No lifts yet."],
  liftLine2SectionMissing: ["SkiResort.Hub.LIFT_LINE2[SectionMissing]", "Gap in the line"],
  liftLine2Unfinished: ["SkiResort.Hub.LIFT_LINE2[Unfinished]", "Not joined to both stations"],
  liftLine2StationsPair: ["SkiResort.Hub.LIFT_LINE2[StationsPair]", "No lift line yet"],
  liftLine2StationsBaseOnly: ["SkiResort.Hub.LIFT_LINE2[StationsBaseOnly]", "No top station yet"],
  liftLine2StationsTopOnly: ["SkiResort.Hub.LIFT_LINE2[StationsTopOnly]", "No base station yet"],
  liftRide: ["SkiResort.Hub.LIFT_RIDE", "Ride time"],
  liftLength: ["SkiResort.Hub.LIFT_LENGTH", "Length"],
  liftRise: ["SkiResort.Hub.LIFT_RISE", "Rise"],
  liftCapacity: ["SkiResort.Hub.LIFT_CAPACITY", "Capacity"],
  // LIFT_RIDE_TIP and LIFT_CAPACITY_TIP are in HUB_FMT ({SPEED}, {SEATS} per lift type). The totals row of the Lifts view sums
  // several types, so it takes this plain tip. The total sums only the lifts that carry.
  liftsTotalCapacityTip: ["SkiResort.Hub.LIFTS_TOTAL_CAPACITY_TIP", "Lifts that take riders now. None without power. Tram: time at station stops included."],
  liftRuns: ["SkiResort.Hub.LIFT_RUNS", "Trails it serves"],
  liftCost: ["SkiResort.Hub.LIFT_COST", "Upkeep"],
  // hubRules.liftCostReason picks the key. A lift without power pays a quarter, or a tenth with no open trail: its line names no share.
  liftCostReducedNoPower: ["SkiResort.Hub.LIFT_COST_REDUCED[NoPower]", "Reduced: no power"],
  liftCostReducedUnfinished: ["SkiResort.Hub.LIFT_COST_REDUCED[Unfinished]", "A quarter while unfinished"],
  liftCostReducedSectionMissing: ["SkiResort.Hub.LIFT_COST_REDUCED[SectionMissing]", "A quarter while a section is missing"],
  // a complete, powered lift in a ski area with no counted run
  liftCostReducedNoOpenRun: ["SkiResort.Hub.LIFT_COST_REDUCED[NoOpenRun]", "A tenth: no open trail"],
  // the player's Close lift holds it (LiftRow.billedClosed)
  liftCostReducedClosed: ["SkiResort.Hub.LIFT_COST_REDUCED[Closed]", "A tenth: closed by you"],
  // closed by the player, outside the lift hours, not yet for a full day (hubRules.liftCostFullClosed)
  liftCostFullClosed: ["SkiResort.Hub.LIFT_COST_FULL_CLOSED", "Full price until closed for a full day"],
  liftsTotalLength: ["SkiResort.Hub.LIFTS_TOTAL_LENGTH", "Total lift length"],
  liftsTotalCapacity: ["SkiResort.Hub.LIFTS_TOTAL_CAPACITY", "Capacity, running lifts"],
  liftsRatedCapacity: ["SkiResort.Hub.LIFTS_TOTAL_CAPACITY_RATED", "All complete lifts"],
  liftSections: ["SkiResort.Hub.LIFT_SECTIONS", "Sections"],
  liftTowers: ["SkiResort.Hub.LIFT_TOWERS", "Towers"],
  liftChairs: ["SkiResort.Hub.LIFT_CHAIRS", "Chairs"],
  liftStraight: ["SkiResort.Hub.LIFT_STRAIGHT", "Stations straight (180°)"],
  liftTowerRemoved: ["SkiResort.Hub.LIFT_TOWER_REMOVED", "A tower was removed by another tool."],
  liftNameTip: ["SkiResort.Hub.LIFT_NAME_TIP", "The name is stored on the base station, or on the top station while there is no base."],
  liftTramStorm: ["SkiResort.Hub.LIFT_TIP[TramStorm]", "Stops only in the strongest storms."],
  liftTBarStorm: ["SkiResort.Hub.LIFT_TIP[TBarStorm]", "Keeps running in storms."],
  liftMidStation: ["SkiResort.Hub.LIFT_MID_STATION", "Mid station"],
  midStraight: ["SkiResort.Hub.LIFT_MID_WAY[Straight]", "Straight"],
  midLeft: ["SkiResort.Hub.LIFT_MID_WAY[Left]", "Left"],
  midRight: ["SkiResort.Hub.LIFT_MID_WAY[Right]", "Right"],
  liftSignTip: ["SkiResort.Hub.LIFT_SIGN_TIP", "A lift belongs to its base station's ski area."],
  // The picked lift's rider rows (LiftRiders.tsx). Riders are citizens in custody (SkiRiderSystem).
  // This text says what the player gets from Close lift: boarding stops, the chairs run empty, then stop.
  liftClose: ["SkiResort.Hub.LIFT_CLOSE", "Close lift"],
  liftCloseTip: ["SkiResort.Hub.LIFT_CLOSE_TIP", "Boarding stops. Chairs stop when the last rider arrives."],
  liftCloseTipLine: ["SkiResort.Hub.LIFT_CLOSE_TIP[Line]", "Skiers in line go to another lift in reach, or leave."],
  liftCloseTipDay: ["SkiResort.Hub.LIFT_CLOSE_TIP[Day]", "A lift closed for a full day also costs less at night, and adds no attraction."],
  liftCostWhileRunning: ["SkiResort.Hub.LIFT_COST_WHILE[Running]", "Upkeep, running"],
  liftCostWhileClosed: ["SkiResort.Hub.LIFT_COST_WHILE[Closed]", "Upkeep, closed and empty"],
  /* the lower lift of a mid station (LiftRow.summer) */
  liftSummer: ["SkiResort.Hub.LIFT_SUMMER", "Open in summer"],
  liftSummerTip: ["SkiResort.Hub.LIFT_SUMMER[Tip]", "Both lifts carry sightseers, if a lodge is near a base station."],
  liftSummerCost: ["SkiResort.Hub.LIFT_SUMMER[Cost]", "Upkeep in summer, both"],
  // The Close lift flag is the base station's, so it closes every lift loading there (LiftRiderCount.shared >= 2)
  // The picked lift's Edit (the lift tool on that lift; the camera flies there)
  liftEdit: ["SkiResort.Hub.LIFT_EDIT", "Edit"],
  liftServiceClosing: ["SkiResort.Hub.LIFT_SERVICE[Closing]", "Closing"],
  liftServiceClosed: ["SkiResort.Hub.LIFT_SERVICE[Closed]", "Closed"],
  liftRidersRiding: ["SkiResort.Hub.LIFT_RIDERS[Riding]", "Riding"],
  /* a closed lift's riders on its carriers */
  liftRidersStillRiding: ["SkiResort.Hub.LIFT_RIDERS[StillRiding]", "Still riding"],
  liftRidersStillRidingTip: ["SkiResort.Hub.LIFT_RIDERS_TIP[StillRiding]", "Nobody boards while it is closed."],
  liftRidersRidingTip: ["SkiResort.Hub.LIFT_RIDERS_TIP[Riding]", "Each rider is a citizen of the city."],
  liftRidersLine: ["SkiResort.Hub.LIFT_RIDERS[Line]", "In line"],
  liftRidersLineTip: ["SkiResort.Hub.LIFT_RIDERS_TIP[Line]", "Each passing chair or cabin takes as many as it has seats."],
  liftRidersWay: ["SkiResort.Hub.LIFT_RIDERS[Way]", "On the way"],
  liftRidersWayTip: ["SkiResort.Hub.LIFT_RIDERS_TIP[Way]", "Skiers walking to the line, or down from a top no trail leaves. Hidden until they reach the line."],
  /* a summer tram's riders are sightseers (hubRules.liftRidersSightseeing) */
  liftRidersWayTipSightseeing: ["SkiResort.Hub.LIFT_RIDERS_TIP[WaySightseeing]", "Sightseers walking to the line. Hidden until they reach the line."],
  /* a closed lift's walkers already out of their lodge (hubRules.liftStillOnWay) */
  liftRidersStillWay: ["SkiResort.Hub.LIFT_RIDERS[StillWay]", "Still on the way"],
  liftRidersStillWayTip: ["SkiResort.Hub.LIFT_RIDERS_TIP[StillWay]", "Out of the lodge before the close. They turn back at the line."],
  // Skiers on a run after this lift (LiftRiderCount.skiing)
  liftRidersSkiing: ["SkiResort.Hub.LIFT_RIDERS[Skiing]", "Skiing"],
  liftRidersSkiingTip: ["SkiResort.Hub.LIFT_RIDERS_TIP[Skiing]", "Skiers from this lift on a trail or gliding to a lift nearby. Then they queue or go home."],
  liftTopNowhere: ["SkiResort.Hub.LIFT_TOP_NOWHERE", "No open trail starts at its top and no other lift starts near it. Skiers who ride it come back down out of sight."],
  liftRidersNone: ["SkiResort.Hub.LIFT_RIDERS_NONE", "No riders now"],
  // the lift row says why a lift gets no riders
  liftNoRidersWay: ["SkiResort.Hub.LIFT_NO_RIDERS_WAY", "No riders: no trail or lift leads to its base"],
  liftNoRidersUnfed: ["SkiResort.Hub.LIFT_NO_RIDERS_UNFED", "No riders: only reached from lifts without riders"],
  liftWaitLongTip: ["SkiResort.Hub.LIFT_WAIT_TIP[Long]", "The line takes longer to board than the ride lasts: this lift limits the skiers here. To shorten it, build a second or faster lift."],
  liftWaitLong: ["SkiResort.Hub.LIFT_WAIT_FLAG[Long]", "Long line"],
  followSkier: ["SkiResort.Hub.FOLLOW_SKIER", "Follow a skier"],
  followSkierTip: ["SkiResort.Hub.FOLLOW_SKIER_TIP", "Follows a random skier of this lift."],
  /* a summer tram carries sightseers: the button follows a rider */
  followRider: ["SkiResort.Hub.FOLLOW_SKIER[Rider]", "Follow a rider"],
  followRiderTip: ["SkiResort.Hub.FOLLOW_SKIER_TIP[Rider]", "Follows a random rider of this lift."],
  alignOffset: ["SkiResort.LiftTooltip.ALIGN_OFFSET", "Offset from the straight line"],
  alignAngle: ["SkiResort.LiftTooltip.ALIGN_ANGLE", "Angle off straight"],

  sectionGuests: ["SkiResort.Hub.SECTION[Guests]", "Guests"],
  /* the Ski days row and its tooltip body */
  guestsRowSkiDays: ["SkiResort.Hub.GUESTS_ROW[SkiDays]", "Reached a lodge"],
  guestsTipSkiDays: ["SkiResort.Hub.GUESTS_TIP[SkiDays]", "Skiers sent out on a ski day, counted when they reach a lodge. They also count as residents or tourists."],
  /* the three group headers of the Guests table and the dim note under the first */
  guestsGroupLodges: ["SkiResort.Hub.GUESTS_GROUP[Lodges]", "At the lodges"],
  guestsGroupSent: ["SkiResort.Hub.GUESTS_GROUP[Sent]", "Ski-day trips"],
  guestsGroupTickets: ["SkiResort.Hub.GUESTS_GROUP[Tickets]", "Lift tickets"],
  /* the CAR SPACES fold over the car space rows, said once instead of on every row */
  guestsGroupCarSpaces: ["SkiResort.Hub.GUESTS_GROUP[CarSpaces]", "Car spaces"],
  /* the LODGE SEATS fold above the car spaces, one row per active own lodge (LodgeSeats.tsx). Its value is the area's
     people inside over its seats ("{N} of {SEATS}"). Words: seats = the lodge's visitor capacity (vanilla), people inside = vanilla's count. */
  guestsGroupSeats: ["SkiResort.Hub.GUESTS_GROUP[Seats]", "Lodge seats"],
  guestsTipSeatsAll: ["SkiResort.Hub.GUESTS_TIP[SeatsAll]", "People inside each lodge now, of its seats. Lunch skiers and other visitors share the seats."],
  /* only while the shown area's lodges are over full now or were today */
  seatsTipOverFull: ["SkiResort.Hub.SEATS_TIP[OverFull]", "Over full: skiers leave earlier, and visitors from town choose other places."],
  seatsTipLever: ["SkiResort.Hub.SEATS_TIP[Lever]", "To seat more guests, build another road lodge."],
  /* a lodge that takes no arrivals (the Hut, the Summit, an off-road lodge) */
  seatsTipNoArrivals: ["SkiResort.Hub.SEATS_TIP[NoArrivals]", "Guests arrive only at road lodges. Skiers come here for lunch from the lift stations nearby."],
  /* the same lodge with the lunch break off in Options, and the header tip's line for that switch */
  seatsTipNoArrivalsOff: ["SkiResort.Hub.SEATS_TIP[NoArrivalsOff]", "Guests arrive only at road lodges, so no skier sits here while the lunch break is off."],
  seatsTipLunchOff: ["SkiResort.Hub.SEATS_TIP[LunchOff]", "The lunch break is off in the advanced Options."],
  /* the header tip's extra line while no trail is open */
  seatsTipSummer: ["SkiResort.Hub.SEATS_TIP[Summer]", "No skiers while no trail is open. Visitors from town still come."],
  guestsNoteNeverSki: ["SkiResort.Hub.GUESTS_NOTE[NeverSki]", "Includes visitors who never ski"],
  guestsRowTourists: ["SkiResort.Hub.GUESTS_ROW[Tourists]", "Tourists"],
  guestsRowGroups: ["SkiResort.Hub.GUESTS_ROW[Groups]", "Tourist groups"],
  guestsRowResidents: ["SkiResort.Hub.GUESTS_ROW[Residents]", "Residents"],
  guestsRowPaid: ["SkiResort.Hub.GUESTS_ROW[Paid]", "Paid"],
  /* the car space rows under the folds (GuestsView LodgeParkingLines): SkiParkingRules.RadiusM, per lodge */
  /* the CAR SPACES fold header: its value is the total over the rows, one per active road lodge */
  guestsTipTourists: ["SkiResort.Hub.GUESTS_TIP[Tourists]", "People in tourist groups that arrived at this ski area's lodges or Welcome Sign."],
  guestsTipGroups: ["SkiResort.Hub.GUESTS_TIP[Groups]", "Tourists arrive in groups. Each group counts once."],
  guestsTipResidents: ["SkiResort.Hub.GUESTS_TIP[Residents]", "Residents of your city who came to a lodge for leisure."],
  guestsTipTickets: ["SkiResort.Hub.GUESTS_TIP[Tickets]", "Paid by each guest's household into your city's balance."],
  guestsLastNa: ["SkiResort.Hub.GUESTS_LAST_NA", "Not counted: counting starts when the city loads."],
  guestsLastPartial: ["SkiResort.Hub.GUESTS_LAST_PARTIAL", "Not counted in full: the city was loaded, or time skipped ahead, during that month."],
  // the ski-day state line (hubRules.skiDayLine, whose Room variants are HUB_FMT) and its tooltips (skiDayTip)
  skiDaysOff: ["SkiResort.Hub.SKI_DAYS[Off]", "Ski days off in Options"],
  skiDaysSignOff: ["SkiResort.Hub.SKI_DAYS[SignOff]", "Closed: Welcome Sign stopped"],
  skiDaysNoRun: ["SkiResort.Hub.SKI_DAYS[NoRun]", "Closed: no open trail"],
  skiDaysNoLodge: ["SkiResort.Hub.SKI_DAYS[NoLodge]", "No lodge for ski days"],
  skiDaysNight: ["SkiResort.Hub.SKI_DAYS[Night]", "Closed for the night"],
  skiDaysFull: ["SkiResort.Hub.SKI_DAYS[Full]", "Full right now"],
  skiDaysTipOff: ["SkiResort.Hub.SKI_DAYS_TIP[Off]", "Locals who ski and Tourists who ski are both 0 in Options."],
  skiDaysTipRuns: ["SkiResort.Hub.SKI_DAYS_TIP[Runs]", "To raise the skier room, draw more or bigger trails. A green trail holds 3 times a black one, a natural trail half as much."],
  skiDaysTipDark: ["SkiResort.Hub.SKI_DAYS_TIP[Dark]", "After sunset only the lit trails hold skiers. To raise the skier room, light more of them."],
  skiDaysTipLodges: ["SkiResort.Hub.SKI_DAYS_TIP[Lodges]", "To raise the skier room, build more or bigger lodges. Powder adds up to 25%."],
  // The lift term of the skier room.
  skiDaysTipLifts: ["SkiResort.Hub.SKI_DAYS_TIP[Lifts]", "To raise the skier room, build another lift or a lift type with more seats per hour. Powder adds no seats."],
  // the Overview tourism group.
  spendRow: ["SkiResort.Hub.SPEND_ROW", "Tourist spending drawn"],
  spendTip: ["SkiResort.Hub.SPEND_TIP", "Estimate: this ski area's share of what tourists spend in the city each month."],
  spendTipBusiness: ["SkiResort.Hub.SPEND_TIP[Business]", "Businesses earn it. The city gets only the tax on their profit."],
  spendTipTo: ["SkiResort.Hub.SPEND_TIP[TO]", "Tourism Overhaul gives tourists larger budgets, so this figure is much higher than without it."],
  bonusRow: ["SkiResort.Hub.BONUS_ROW", "Resort tourism bonus"],
  bonusOff: ["SkiResort.Hub.BONUS_OFF", "Off"],
  bonusTip: ["SkiResort.Hub.BONUS_TIP", "Raises the whole city's Tourist Appeal, as an airport does: more tourists in the city, not more skiers on the trails."],
  bonusTipSeason: ["SkiResort.Hub.BONUS_TIP[Season]", "It is highest in the ski season, when the most trails are open."],
  bonusTipOff: ["SkiResort.Hub.BONUS_TIP[Off]", "The bonus is turned off in Options."],
  bonusTipBase: ["SkiResort.Hub.BONUS_TIP[Base]", "A ski area with a running lift and a lodge"],
  bonusTipOpen: ["SkiResort.Hub.BONUS_TIP[Open]", "Share of the resort open now"],
  touristsRow: ["SkiResort.Hub.TOURISTS_ROW", "Tourists in the city"],
  touristsTip: ["SkiResort.Hub.TOURISTS_TIP", "The average over the last game day. The count rises toward evening and falls at night, by about a fifth."],
  touristsTipWeather: ["SkiResort.Hub.TOURISTS_TIP[Weather]", "The game's Tourism view shows this hour's weather. It only changes how many new tourists arrive."],
  touristsTipSnow: ["SkiResort.Hub.TOURISTS_TIP[Snow]", "Snowfall raises it by up to 30%. A storm or deep cold lowers it by up to 30%. Winters average near 0."],
  touristsTipTo: ["SkiResort.Hub.TOURISTS_TIP[TO]", "Tourism Overhaul handles the arrivals in this city, so the weather effect changes nothing here."],
  hotelRow: ["SkiResort.Hub.HOTEL_ROW", "Staying at resort hotels"],
  // the trip-planner note (Known / KnownOff carry {NAME}: HUB_FMT)
  tripPlannerNoteUnknown: ["SkiResort.Hub.TRIP_PLANNER_NOTE[Unknown]", "Part of the game's trip planner is disabled (another mod, or a game error), so trip times can differ."],
  tripPlannerNoteUnknownOff: ["SkiResort.Hub.TRIP_PLANNER_NOTE[UnknownOff]", "Ski days off: the game's leisure systems are disabled (another mod, or a game error)."],
  tripPlannerTip: ["SkiResort.Hub.TRIP_PLANNER_TIP", "Read at each city load. The mod log lists the systems and mods."],
  guestsNoteWhere: ["SkiResort.Hub.GUESTS_NOTE[Where]", "Counted when tourists arrive at this ski area's lodge or Welcome Sign, and when residents come to a lodge for leisure."],
  guestsNoteSinceLoad: ["SkiResort.Hub.GUESTS_NOTE[SinceLoad]", "Counting started when you loaded the city, partway through the month."],
  ticketsNoteOff: ["SkiResort.Hub.TICKETS_NOTE[Off]", "Lift tickets off: price 0 in Options"],
  ticketsNoteNoEfficiency: ["SkiResort.Hub.TICKETS_NOTE[NoEfficiency]", "No lift tickets: Welcome Sign stopped"],
  ticketsNoteNothingOpen: ["SkiResort.Hub.TICKETS_NOTE[NothingOpen]", "No trail is open, so trams sell rides at half the ticket price"],
  ticketsNoteNotKnownYet: ["SkiResort.Hub.TICKETS_NOTE[NotKnownYet]", "Lift tickets: checking the trails"],

  sectionMoney: ["SkiResort.Hub.SECTION[Money]", "Finances"],
  moneyTicketsOff: ["SkiResort.Hub.MONEY_TICKETS[Off]", "Lift tickets: off"],
  moneyRowTickets: ["SkiResort.Hub.MONEY_ROW[Tickets]", "Lift tickets"],
  moneyTicketsTip: ["SkiResort.Hub.MONEY_TICKETS_TIP", "Each paying guest's ticket price, paid on arrival."],
  sectionCosts: ["SkiResort.Hub.SECTION[Costs]", "Running costs"],
  sectionIncome: ["SkiResort.Hub.SECTION[Income]", "Income"],
  sectionPrices: ["SkiResort.Hub.SECTION[Prices]", "Prices"],
  sectionPass: ["SkiResort.Hub.SECTION[Pass]", "Season pass"],
  moneyRowRuns: ["SkiResort.Hub.MONEY_ROW[Runs]", "Trails"],
  moneyRowBus: ["SkiResort.Hub.MONEY_ROW[Bus]", "Ski bus"],
  moneyTipBusBooked: ["SkiResort.Hub.MONEY_TIP[BusBooked]", "A coach bill from earlier this month. Ski Bus Depots no longer have one."],
  moneyTipRunsBooked: ["SkiResort.Hub.MONEY_TIP[RunsBooked]", "Trail upkeep. Today's rate per month, by kind:"],
  moneyRowBuildings: ["SkiResort.Hub.MONEY_ROW[Buildings]", "Building upkeep"],
  moneyRowWages: ["SkiResort.Hub.MONEY_ROW[Wages]", "Staff wages"],
  /* the Staff wages tooltip's last line (OffSeasonRules, the Options setting Half staff with no open trail, default on) */
  moneyTipOffSeason: ["SkiResort.Hub.MONEY_TIP[OffSeason]", "After half a day with no open trail, lodges and the school keep half their staff (advanced Options). Off-season lifts need none, except running trams."],
  moneyNet: ["SkiResort.Hub.MONEY_NET", "Net so far"],
  moneyTipNet: ["SkiResort.Hub.MONEY_TIP[Net]", "Income minus all costs: the rows above add up to it."],
  moneyNotePanel: ["SkiResort.Hub.MONEY_NOTE[Panel]", "This month so far. Income, lifts and trails: as booked. Buildings and wages: today's rate × the share of the month gone."],
  moneyNoteRwh: ["SkiResort.Hub.MONEY_NOTE[Rwh]", "Detected: Realistic Workplaces. The real bill can differ."],
  moneyNoteDistrict: ["SkiResort.Hub.MONEY_NOTE[District]", "Guests who paid the entry fee of a park district skip the lift ticket."],
  moneyNoteEst: ["SkiResort.Hub.MONEY_NOTE[Est]", "≈ Some income or costs are not counted yet and show as 0."],
  // the lodge-spend income row (drawn only while lodgeSpendMonth > 0, hubRules.lodgeSpendShown)
  moneyRowLodgeSpend: ["SkiResort.Hub.MONEY_ROW[LodgeSpend]", "Lodge spend"],
  moneyRowPassesMonth: ["SkiResort.Hub.MONEY_ROW[PassesMonth]", "Passes"],
  moneyTipLodgeSpend: ["SkiResort.Hub.MONEY_TIP[LodgeSpend]", "What ski guests spend at the lodges. Per guest: advanced Options."],
  // rows drawn while passes are on or used (hubRules.passesShown)
  moneyTipPasses: ["SkiResort.Hub.MONEY_TIP[Passes]", "Holders ski free. About three in ten plan a ski day, more on fresh snow."],
  moneyTipPassHolders: ["SkiResort.Hub.MONEY_TIP[PassHolders]", "Visits by guests on a pass, not passes sold. A season pass pays nothing now, a destination pass its day fee."],
  guestsRowPassHolders: ["SkiResort.Hub.GUESTS_ROW[PassHolders]", "On a pass"],
  guestsTipPassHolders: ["SkiResort.Hub.GUESTS_TIP[PassHolders]", "Residents on a season pass and tourists on a destination pass."],
  // lessons, the pre-season sale, the city-income estimate (shown under Tourism Overhaul too)
  moneyTipLessons: ["SkiResort.Hub.MONEY_TIP[Lessons]", "One lesson per guest. Share: advanced Options."],
  moneyTipPassesPre: ["SkiResort.Hub.MONEY_TIP[PassesPre]", "Passes bought at home, not on a ski day. Counts in the net of the sale month."],
  guestsRowLessons: ["SkiResort.Hub.GUESTS_ROW[Lessons]", "Lessons"],
  guestsRowPriceTurned: ["SkiResort.Hub.GUESTS_ROW[PriceTurned]", "Turned away by price"],
  guestsTipPriceTurned: ["SkiResort.Hub.GUESTS_TIP[PriceTurned]", "Tourist groups on an outing who left at the ticket price, paying nothing. To keep them, lower the ticket or build better lodges."],
  guestsTipLessons: ["SkiResort.Hub.GUESTS_TIP[Lessons]", "Guests who took a lesson, one each. Residents who take lessons ski harder trails over the seasons."],
  unlinkedMoney: ["SkiResort.Hub.UNLINKED_MONEY", "Trails and lifts that are not linked earn nothing. Their upkeep is still charged."],

  buildEmpty: ["SkiResort.Hub.BUILD_EMPTY", "No building tools were reported. See SkiResortMod.Mod.log."],
  buildActive: ["SkiResort.Hub.BUILD_ACTIVE", "In use"],
  locked: ["SkiResort.Hub.LOCKED", "Not available yet"],
  buildHintSign: ["SkiResort.Hub.BUILD_HINT_SIGN", "Starts a ski area. Lifts and trails within its radius (straight line) join it."],
  buildShortSchool: ["SkiResort.Hub.BUILD_SHORT[School]", "Teaches on green trails and cat tracks."],
  buildShortDepot: ["SkiResort.Hub.BUILD_SHORT[Depot]", "Buses for your bus lines."],
  buildHintFence: ["SkiResort.Hub.BUILD_HINT_FENCE", "Decorative only."],
  buildShortShed: ["SkiResort.Hub.BUILD_SHORT[Shed]", "Avalanche debris never lands on a road, track or path under it. Debris elsewhere halves car and train speed. On a ski area's own road it stops new ski days until cleared."],
  buildShortPatrol: ["SkiResort.Hub.BUILD_SHORT[Patrol]", "Covers the steep trails nearby."],
  buildShortGroomingShed: ["SkiResort.Hub.BUILD_SHORT[GroomingShed]", "The snow groomers' garage and workshop."],
  buildShortPumpHouse: ["SkiResort.Hub.BUILD_SHORT[PumpHouse]", "Houses the snowmaking pumps."],
  buildShortCannon: ["SkiResort.Hub.BUILD_SHORT[Cannon]", "Clears start zones after snowfall. Their trails open on time."],
  buildShortTBar: ["SkiResort.Hub.BUILD_SHORT[TBar]", "Low cost. Keeps running in storms. Adds to a terrain park it serves."],
  buildTipDepot: ["SkiResort.Hub.BUILD_TIP_DEPOT", "It has 6 buses for the city's bus lines. Guests ride a line that stops at a lodge. No skier room, no score."],
  buildTipSchool: ["SkiResort.Hub.BUILD_TIP_SCHOOL", "+12 score while a <icon:green> trail or cat track is <icon:openpatchy>. Residents ski 20% more often."],
  /* the A-frame, Chalet and Grand tiles (buildItems.ts ROAD_OPTIONAL_LODGES): LodgeSupplyRule, BaseAreaRules.OutlineM */
  buildTipOnce: ["SkiResort.Hub.BUILD_TIP_ONCE", "One-time"],
  buildTipMonth: ["SkiResort.Hub.BUILD_TIP_MONTH", "Per month"],
  buildMonthNone: ["SkiResort.Hub.BUILD_MONTH_NONE", "Nothing"],
  buildMonthStation: ["SkiResort.Hub.BUILD_MONTH_STATION", "Priced per lift by length: both stations and the line."],
  buildTipReshape: ["SkiResort.Hub.BUILD_TIP_RESHAPE", "A trail made larger later pays only the difference."],
  buildTipGroomedOff: ["SkiResort.Hub.BUILD_TIP_GROOMED_OFF", "Not groomed"],
  buildTipStepsOnce: ["SkiResort.Hub.BUILD_TIP_STEPS_ONCE", "One-time fee per trail, the first time a feature is on."],
  // a building tile's draw rows (vanilla's labels, DRAW_LABEL) end with Workers. Then comes one terrain line from the prefab's
  // BuildingTerraformOverride (buildItems.ts BUILDING_DRAW.terrain: level / cut / slope)
  buildTipWorkers: ["SkiResort.Hub.BUILD_TIP_WORKERS", "Workers"],
  terrainLevel: ["SkiResort.Hub.TERRAIN[Level]", "Levels the ground"],
  terrainCut: ["SkiResort.Hub.TERRAIN[Cut]", "Cuts a level pad"],
  terrainSlope: ["SkiResort.Hub.TERRAIN[Slope]", "Sits on the slope"],

  tileHistory: ["SkiResort.Hub.TILE[History]", "History"],
  tileTipHistory: ["SkiResort.Hub.TILE_TIP[History]", "Guests and finances of every month this ski area has recorded."],
  /* the Buildings view and its tile */
  tileBuildings: ["SkiResort.Hub.TILE[Buildings]", "Buildings"],
  tileTipBuildings: ["SkiResort.Hub.TILE_TIP[Buildings]", "Open now, of all buildings in this ski area, those used as lodges too."],
  tileTipOffSeason: ["SkiResort.Hub.TILE_TIP[OffSeason]", "The number in this ski area. The area is closed for the season."],
  buildingsEmpty: ["SkiResort.Hub.BUILDINGS_EMPTY", "No buildings yet."],
  buildingsRowSeats: ["SkiResort.Hub.BUILDINGS_ROW[Seats]", "Seats"],
  buildingsTipClosed: ["SkiResort.Hub.BUILDINGS_TIP[Closed]", "Closed in the off-season."],
  buildingsUnlinked: ["SkiResort.Hub.BUILDINGS_UNLINKED", "They belong to no ski area and count for none."],
  /* the grooming shed and pump house folds and the snowmaking order (BuildingsView) */
  opsGroomers: ["SkiResort.Hub.OPERATIONS[Groomers]", "Groomers"],
  opsPumps: ["SkiResort.Hub.OPERATIONS[Pumps]", "Pumps"],
  opsTonight: ["SkiResort.Hub.OPERATIONS[Tonight]", "Grooming tonight"],
  opsTrails: ["SkiResort.Hub.OPERATIONS[Trails]", "Trails groomed tonight"],
  opsMissed: ["SkiResort.Hub.OPERATIONS[Missed]", "Trails missed tonight"],
  opsGuestLoss: ["SkiResort.Hub.OPERATIONS[GuestLoss]", "Guests lost to missed grooming"],
  opsSnowNow: ["SkiResort.Hub.OPERATIONS[SnowNow]", "Making snow now"],
  opsNoGuns: ["SkiResort.Hub.OPERATIONS[NoGuns]", "Snowmaking is off on every trail."],
  opsNoGunsOne: ["SkiResort.Hub.OPERATIONS[NoGunsOne]", "Snowmaking is off on 1 trail."],
  opsAddGunsFree: ["SkiResort.Hub.OPERATIONS[AddGunsFree]", "Add snow guns"],
  opsAddGunsAgain: ["SkiResort.Hub.OPERATIONS[AddGunsAgain]", "Click again to add them"],
  opsNeeded: ["SkiResort.Hub.OPERATIONS[Needed]", "Needed from"],
  opsAreaTip: ["SkiResort.Hub.OPERATIONS_TIP[Area]", "All working grooming sheds of this ski area together."],
  opsAreaPumpTip: ["SkiResort.Hub.OPERATIONS_TIP[AreaPumps]", "All working pump houses of this ski area together."],
  opsMissedLever: ["SkiResort.Hub.OPERATIONS_TIP[Missed]", "To groom every trail, add a groomer."],
  opsGuestLossTip: ["SkiResort.Hub.OPERATIONS_TIP[GuestLoss]", "A trail that is never groomed draws 25% fewer guests. A trail groomed in part loses fewer."],
  opsPumpLever: ["SkiResort.Hub.OPERATIONS_TIP[Pumps]", "To open sooner, add a pump."],
  opsOrder: ["SkiResort.Hub.OPERATIONS[Order]", "Snowmaking order"],
  opsOrderNote: ["SkiResort.Hub.OPERATIONS[OrderNote]", "A trail short of its opening depth gets snow before every other trail."],
  opsUp: ["SkiResort.Hub.OPERATIONS[Up]", "Earlier"],
  opsDown: ["SkiResort.Hub.OPERATIONS[Down]", "Later"],
  /* the season line above the trail list (SeasonDates.tsx) */
  seasonTitle: ["SkiResort.Hub.SEASON[Title]", "Ski season"],
  seasonOpens: ["SkiResort.Hub.SEASON[Opens]", "Opening month"],
  seasonOpensTip: ["SkiResort.Hub.SEASON_TIP[Opens]", "A trail opens once it has enough snow."],
  seasonLast: ["SkiResort.Hub.SEASON[Last]", "Last month"],
  seasonLastTip: ["SkiResort.Hub.SEASON_TIP[Last]", "The trails close at the end of this month, even with snow left."],
  seasonLastMapTip: ["SkiResort.Hub.SEASON_TIP[LastMap]", "An open trail stays open after this month while its snow lasts."],
  seasonYearTip: ["SkiResort.Hub.SEASON_TIP[Year]", "The season lasts all year. The trails open and close with the snow."],
  seasonMapNone: ["SkiResort.Hub.SEASON_TIP[MapNone]", "The map's climate has no ski season of its own."],
  seasonOwnOver: ["SkiResort.Hub.SEASON_TIP[OwnOver]", "This ski area is outside its season months."],
  opsWordMaking: ["SkiResort.Hub.OPERATIONS_WORD[Making]", "Making snow"],
  opsWordWaiting: ["SkiResort.Hub.OPERATIONS_WORD[Waiting]", "Waiting"],
  opsWordDone: ["SkiResort.Hub.OPERATIONS_WORD[Done]", "Deep enough"],
  opsWordWarm: ["SkiResort.Hub.OPERATIONS_WORD[Warm]", "Too warm"],
  opsWordOff: ["SkiResort.Hub.OPERATIONS_WORD[Off]", "Off"],
  opsNoticeClose: ["SkiResort.Hub.OPERATIONS_NOTICE[Close]", "Dismiss"],
  historyScopeArea: ["SkiResort.Hub.HISTORY[ScopeArea]", "This ski area"],
  historyScopeCity: ["SkiResort.Hub.HISTORY[ScopeCity]", "Whole city"],
  historyTipScope: ["SkiResort.Hub.HISTORY_TIP[Scope]", "Whole city adds every ski area that exists now. A deleted one takes its history with it. No attraction line: each area has its own."],
  historyRange12: ["SkiResort.Hub.HISTORY[Range12]", "12 months"],
  historyRangeSeasons: ["SkiResort.Hub.HISTORY[RangeSeasons]", "This season vs last"],
  historyRangeBySeason: ["SkiResort.Hub.HISTORY[RangeBySeason]", "By season"],
  historyTipRange12: ["SkiResort.Hub.HISTORY_TIP[Range12]", "The last 12 months. The month in progress is the last bar."],
  historyTipRangeSeasons: ["SkiResort.Hub.HISTORY_TIP[RangeSeasons]", "This ski season in color, starting 5 months before winter. Last season's same months in gray behind it."],
  historyTipRangeBySeason: ["SkiResort.Hub.HISTORY_TIP[RangeBySeason]", "One bar per ski season: the average month, so partial seasons compare fairly."],
  historyTipRangeOff: ["SkiResort.Hub.HISTORY_TIP[RangeOff]", "Not enough months recorded yet."],
  historyGuests: ["SkiResort.Hub.HISTORY[Guests]", "Guests"],
  historyAttraction: ["SkiResort.Hub.HISTORY[Attraction]", "Attraction"],
  historyTipAttraction: ["SkiResort.Hub.HISTORY_TIP[Attraction]", "The attraction score and the snow when each month closed. A season shows its averages."],
  historyTourists: ["SkiResort.Hub.HISTORY[Tourists]", "Tourists"],
  historyResidents: ["SkiResort.Hub.HISTORY[Residents]", "Residents"],
  historySkiDays: ["SkiResort.Hub.HISTORY[SkiDays]", "Ski-day trips"],
  historyTickets: ["SkiResort.Hub.HISTORY[Tickets]", "Lift tickets"],
  historyLodge: ["SkiResort.Hub.HISTORY[Lodge]", "Lodge spend"],
  historyPasses: ["SkiResort.Hub.HISTORY[Passes]", "Passes"],
  historyLessons: ["SkiResort.Hub.HISTORY[Lessons]", "Lessons"],
  historyLifts: ["SkiResort.Hub.HISTORY[Lifts]", "Lifts"],
  historyRuns: ["SkiResort.Hub.HISTORY[Runs]", "Trails"],
  historyStaff: ["SkiResort.Hub.HISTORY[Staff]", "Buildings and wages"],
  historyNet: ["SkiResort.Hub.HISTORY[Net]", "Net"],
  /* the revenue chart's Net row tooltip, its first line (the income, costs and net rows follow it) */
  historyNetTip: ["SkiResort.Hub.HISTORY[NetTip]", "Income minus costs of the season. The percent is the net as a share of income."],
  historyIncome: ["SkiResort.Hub.HISTORY[Income]", "Income"],
  historyCosts: ["SkiResort.Hub.HISTORY[Costs]", "Costs"],
  // the season page's totals (SeasonView), lines without a placeholder
  historySeasonTip: ["SkiResort.Hub.HISTORY_SEASON[Tip]", "Season totals so far, this month included."],
  historySeasonNoCompare: ["SkiResort.Hub.HISTORY_SEASON[NoCompare]", "No change yet: last season has no data for the same months, or this season has no whole month."],
  historyBestMonth: ["SkiResort.Hub.HISTORY_SEASON[BestMonth]", "Best month"],
  historyAvgTicket: ["SkiResort.Hub.HISTORY_SEASON[AvgTicket]", "Average ticket"],
  // the season page and the row that opens it
  seasonLinkTip: ["SkiResort.Hub.SEASON_PAGE[LinkTip]", "The season month by month, its totals, and what to improve."],
  seasonTotals: ["SkiResort.Hub.SEASON_PAGE[Totals]", "Season totals"],
  seasonSkiing: ["SkiResort.Hub.SEASON_PAGE[Skiing]", "Skiing"],
  seasonTrips: ["SkiResort.Hub.SEASON_PAGE[Trips]", "Ski months"],
  seasonTripsTip: ["SkiResort.Hub.SEASON_PAGE[TripsTip]", "The first and the last month with a ski-day trip."],
  seasonLiftHours: ["SkiResort.Hub.SEASON_PAGE[LiftHours]", "Lifts open"],
  seasonLiftHoursTip: ["SkiResort.Hub.SEASON_PAGE[LiftHoursTip]", "The share of the season's lift hours in which the lifts could operate. Lifts you closed do not count."],
  seasonHoursNoTrail: ["SkiResort.Hub.SEASON_PAGE[HoursNoTrail]", "No open trail"],
  seasonHoursStorm: ["SkiResort.Hub.SEASON_PAGE[HoursStorm]", "Storm hold"],
  seasonHoursOff: ["SkiResort.Hub.SEASON_PAGE[HoursOff]", "No power or no finished lift"],
  seasonFindings: ["SkiResort.Hub.SEASON_PAGE[Findings]", "What to improve"],
  seasonFindingsTip: ["SkiResort.Hub.SEASON_PAGE[FindingsTip]", "What cost money or stood still."],
  seasonFindGuns: ["SkiResort.Hub.SEASON_PAGE[FindGuns]", "To keep it open, add snow guns to one of its trails."],
  seasonFindPower: ["SkiResort.Hub.SEASON_PAGE[FindPower]", "To open it, connect its power."],
  seasonFindBus: ["SkiResort.Hub.SEASON_PAGE[FindBus]", "To bring guests, add a bus line."],
  // The Overview (OverviewPage.tsx) and its list Worth a look (WorthALook.tsx). LOOK = what a row costs, in one short sentence
  tileOverview: ["SkiResort.Hub.TILE[Overview]", "Overview"],
  /* the resort stars and the season card (ResortStars.tsx, SeasonCard.tsx) */
  starTitle: ["SkiResort.Hub.STARS[Title]", "Resort stars"],
  starTipNext: ["SkiResort.Hub.STARS[TipNext]", "What the next star needs is below."],
  starTip: ["SkiResort.Hub.STARS[Tip]", "A ski area never loses a star."],
  starTipBonus: ["SkiResort.Hub.STARS[TipBonus]", "Each star brings tourists while its attraction holds."],
  starWaits: ["SkiResort.Hub.CONVERT_STARS", "Stars and goals wait until the older trails are converted."],
  starLift: ["SkiResort.Hub.STARS[Lift]", "Lifts"],
  starLodge: ["SkiResort.Hub.STARS[Lodge]", "Lodges"],
  starTrail: ["SkiResort.Hub.STARS[Trail]", "Trails"],
  starGuest: ["SkiResort.Hub.STARS[Guest]", "First guest"],
  starGreen: ["SkiResort.Hub.STARS[Green]", "Green trail"],
  starBlue: ["SkiResort.Hub.STARS[Blue]", "Blue trail"],
  starBlack: ["SkiResort.Hub.STARS[Black]", "Black trail"],
  starSchool: ["SkiResort.Hub.STARS[School]", "Ski school"],
  starPatrol: ["SkiResort.Hub.STARS[Patrol]", "Ski patrol"],
  starMountain: ["SkiResort.Hub.STARS[Mountain]", "Lodge without a road"],
  starExtra: ["SkiResort.Hub.STARS[Extra]", "Park, night skiing or specialty"],
  starHotel: ["SkiResort.Hub.STARS[Hotel]", "Hotel near a lodge"],
  starGood: ["SkiResort.Hub.STARS[Good]", "Good months"],
  starNone: ["SkiResort.Hub.STARS[None]", "None yet"],
  starMore: ["SkiResort.Hub.STARS[More]", "Also needed"],
  starAttraction: ["SkiResort.Hub.STARS[Attraction]", "Attraction"],
  starMonth: ["SkiResort.Hub.STARS[Month]", "Guests in one month"],
  starProfit: ["SkiResort.Hub.STARS[Profit]", "Profit over twelve months"],
  starTipAttraction: ["SkiResort.Hub.STARS_TIP[Attraction]", "With every trail, lift and lodge open. A closed season does not change it."],
  starTipMonth: ["SkiResort.Hub.STARS_TIP[Month]", "Tourists and residents in the best month so far."],
  starTipProfit: ["SkiResort.Hub.STARS_TIP[Profit]", "The net of twelve months in a row is above zero, the summer too."],
  starTipLodge: ["SkiResort.Hub.STARS_TIP[Lodge]", "A building used as a lodge counts too."],
  starTipColor: ["SkiResort.Hub.STARS_TIP[Color]", "It needs a lift. A cat track does not count."],
  starTipMountain: ["SkiResort.Hub.STARS_TIP[Mountain]", "A summit hut, or a lodge that snowcats supply."],
  starTipExtra: ["SkiResort.Hub.STARS_TIP[Extra]", "A terrain park, 3 lit trails, or anything the area is known for."],
  starTipSeason: ["SkiResort.Hub.STARS_TIP[Season]", "At most 4 months of one season year count."],
  starWhyGood: ["SkiResort.Hub.STARS_WHY[Good]", "Good."],
  starWhyGuests: ["SkiResort.Hub.STARS_WHY[Guests]", "Too few guests."],
  starWhyLifts: ["SkiResort.Hub.STARS_WHY[Lifts]", "Lifts closed too long."],
  starWhyFull: ["SkiResort.Hub.STARS_WHY[Full]", "Full too long."],
  starWhyFullTrails: ["SkiResort.Hub.STARS_WHY[FullTrails]", "Full too long: too few trails."],
  starWhyFullLodges: ["SkiResort.Hub.STARS_WHY[FullLodges]", "Full too long: too few lodges."],
  starWhyFullLifts: ["SkiResort.Hub.STARS_WHY[FullLifts]", "Full too long: too few lifts."],
  knownTitle: ["SkiResort.Hub.KNOWN[Title]", "Known for"],
  knownNone: ["SkiResort.Hub.KNOWN[None]", "Nothing yet"],
  knownFamilies: ["SkiResort.Hub.KNOWN[Families]", "Families"],
  knownExperts: ["SkiResort.Hub.KNOWN[Experts]", "Steep trails"],
  knownNight: ["SkiResort.Hub.KNOWN[Night]", "Night skiing"],
  knownBig: ["SkiResort.Hub.KNOWN[Big]", "Big mountain"],
  knownTipFamilies: ["SkiResort.Hub.KNOWN_TIP[Families]", "More children and teenagers: a ski school, 2 green trails and 2 lodges."],
  knownTipNight: ["SkiResort.Hub.KNOWN_TIP[Night]", "More residents in the evening: 3 lit trails, or half of all trails."],
  knownTipMost: ["SkiResort.Hub.KNOWN_TIP[Most]", "At most two of these, the strongest. Nobody comes less often."],
  goalTitle: ["SkiResort.Hub.GOALS[Title]", "Season goals"],
  goalTitleNext: ["SkiResort.Hub.GOALS[TitleNext]", "Goals for next season"],
  goalGuns: ["SkiResort.Hub.GOALS[Guns]", "Trails with snow guns"],
  goalGreen: ["SkiResort.Hub.GOALS[Green]", "Green trails"],
  goalBlue: ["SkiResort.Hub.GOALS[Blue]", "Blue trails"],
  goalBlack: ["SkiResort.Hub.GOALS[Black]", "Black trails"],
  goalSchool: ["SkiResort.Hub.GOALS[School]", "A ski school"],
  goalPark: ["SkiResort.Hub.GOALS[Park]", "A terrain park"],
  goalLit: ["SkiResort.Hub.GOALS[Lit]", "Lit trails"],
  goalLifts: ["SkiResort.Hub.GOALS[Lifts]", "Number of lifts"],
  goalGuests: ["SkiResort.Hub.GOALS[Guests]", "Season guests"],
  goalRides: ["SkiResort.Hub.GOALS[Rides]", "Season lift rides"],
  goalProfit: ["SkiResort.Hub.GOALS[Profit]", "Season profit"],
  goalNoLoss: ["SkiResort.Hub.GOALS[NoLoss]", "No full ski month at a loss"],
  goalNet: ["SkiResort.Hub.GOALS[Net]", "Season net"],
  goalReached: ["SkiResort.Hub.GOALS[Reached]", "Reached"],
  goalTipFullMonth: ["SkiResort.Hub.GOALS_TIP[FullMonth]", "The first and the last ski month of a season do not count."],
  goalTipEnd: ["SkiResort.Hub.GOALS_TIP[End]", "It counts at the end of the season year, five months before winter."],
  goalTipAll: ["SkiResort.Hub.GOALS_TIP[All]", "With all three, the next season opens with a crowd."],
  goalTipMissed: ["SkiResort.Hub.GOALS_TIP[Missed]", "A missed goal costs nothing."],
  goalTipNext: ["SkiResort.Hub.GOALS_TIP[Next]", "What you build now counts already."],
  goalCrowd: ["SkiResort.Hub.GOALS_TIP[Crowd]", "The first morning of this season brings a crowd."],
  cardTitle: ["SkiResort.Hub.SEASON_CARD[Title]", "Season card"],
  cardOver: ["SkiResort.Hub.SEASON_CARD[Over]", "The ski season is over"],
  cardLast: ["SkiResort.Hub.SEASON_CARD[Last]", "Last season's result"],
  cardRecord: ["SkiResort.Hub.SEASON_CARD[Record]", "Best season yet"],
  cardRides: ["SkiResort.Hub.SEASON_CARD[Rides]", "Lift rides"],
  cardNoLoss: ["SkiResort.Hub.SEASON_CARD[NoLoss]", "No full ski month of this season lost money."],
  cardClose: ["SkiResort.Hub.SEASON_CARD[Close]", "Close"],
  ovLook: ["SkiResort.Hub.OVERVIEW[Look]", "Worth a look"],
  ovHide: ["SkiResort.Hub.OVERVIEW[Hide]", "Put aside until the next ski season"],
  ovHideToday: ["SkiResort.Hub.OVERVIEW[HideToday]", "Put aside for today"],
  ovBring: ["SkiResort.Hub.OVERVIEW[Bring]", "Bring back"],
  newsTitle: ["SkiResort.Hub.NEWS[Title]", "News"],
  newsAside: ["SkiResort.Hub.NEWS[Aside]", "Put aside"],
  newsSomeLift: ["SkiResort.Hub.NEWS[SomeLift]", "a lift"],
  newsSomeTrail: ["SkiResort.Hub.NEWS[SomeTrail]", "a trail"],
  newsNone: ["SkiResort.Hub.NEWS[None]", "No news yet"],
  newsDangerOne: ["SkiResort.Hub.NEWS[DangerOne]", "Avalanche danger closed trails on one day"],
  ovToOpen: ["SkiResort.Hub.OVERVIEW[ToOpen]", "To open"],
  ovPassSale: ["SkiResort.Hub.OVERVIEW[PassSale]", "Season pass sale"],
  ovSkiMonths: ["SkiResort.Hub.OVERVIEW[SkiMonths]", "Ski months"],
  ovOnSale: ["SkiResort.Hub.OVERVIEW[OnSale]", "Season pass on sale"],
  ovThisMonth: ["SkiResort.Hub.OVERVIEW[ThisMonth]", "This month"],
  ovUnitScore: ["SkiResort.Hub.OVERVIEW_UNIT[Attraction]", "attraction"],
  ovUnitMonth: ["SkiResort.Hub.OVERVIEW_UNIT[Month]", "a month"],
  ovUnitSeason: ["SkiResort.Hub.OVERVIEW_UNIT[Season]", "last season"],
  ovUnitGuests: ["SkiResort.Hub.OVERVIEW_UNIT[Guests]", "guests"],
  ovHow: ["SkiResort.Hub.OVERVIEW[How]", "How it adds up"],
  ovGuestPage: ["SkiResort.Hub.OVERVIEW[GuestPage]", "All about the guests"],
  ovMoneyPage: ["SkiResort.Hub.OVERVIEW[MoneyPage]", "All income and costs"],
  ovPrices: ["SkiResort.Hub.OVERVIEW[Prices]", "Prices"],
  ovSummer: ["SkiResort.Hub.OVERVIEW[Summer]", "Closed lifts cost a tenth of their upkeep"],
  ovWhyNoLodge: ["SkiResort.Hub.OVERVIEW_WHY[NoLodge]", "Without a lodge it is 0"],
  ovWhyClosed: ["SkiResort.Hub.OVERVIEW_WHY[Closed]", "Closed trails do not count"],
  ovWhyAll: ["SkiResort.Hub.OVERVIEW_WHY[All]", "All trails count"],
  ovStepSign: ["SkiResort.Hub.OVERVIEW_STEP[Sign]", "Welcome Sign"],
  ovStepLift: ["SkiResort.Hub.OVERVIEW_STEP[Lift]", "A lift with power"],
  ovStepTrail: ["SkiResort.Hub.OVERVIEW_STEP[Trail]", "A trail from the top of the lift"],
  ovStepSkier: ["SkiResort.Hub.OVERVIEW_STEP[Skier]", "The first skier"],
  ovStepNextMonth: ["SkiResort.Hub.OVERVIEW_STEP[NextMonth]", "The season starts next month"],
  lookPoints: ["SkiResort.Hub.LOOK[Points]", "Until then it carries nobody and adds no points."],
  lookStops: ["SkiResort.Hub.LOOK[Stops]", "It stands still and still costs money."],
  lookChairs: ["SkiResort.Hub.LOOK[Chairs]", "It still scores but carries nobody."],
  lookRiders: ["SkiResort.Hub.LOOK[Riders]", "It costs its full upkeep and carries nobody."],
  lookLine: ["SkiResort.Hub.LOOK[Line]", "The wait is longer than 15 minutes."],
  lookSkiingOff: ["SkiResort.Hub.LOOK[SkiingOff]", "Guests visit only the lodges."],
  lookTrailsOff: ["SkiResort.Hub.LOOK[TrailsOff]", "Guests only ride up and then go home."],
  lookEfficiency: ["SkiResort.Hub.LOOK[Efficiency]", "It lowers the attraction of the whole ski area."],
  lookNoLodge: ["SkiResort.Hub.LOOK[NoLodge]", "Without a lodge the attraction is 0."],
  lookSummit: ["SkiResort.Hub.LOOK[Summit]", "They score less until a lift or a trail reaches them."],
  lookFewPoints: ["SkiResort.Hub.LOOK[FewPoints]", "They add only a few points each."],
  lookFlat: ["SkiResort.Hub.LOOK[Flat]", "They add no points."],
  lookLooseEnd: ["SkiResort.Hub.LOOK[LooseEnd]", "Skiers do not get across there."],
  problemTrailLooseEndOne: ["SkiResort.Hub.PROBLEM[TrailLooseEndOne]", "One trail end stops short of another trail"],
  lookSchool: ["SkiResort.Hub.LOOK[School]", "The school adds nothing to the attraction."],
  lookFar: ["SkiResort.Hub.LOOK[Far]", "They live too far away for a ski day."],
  lookLate: ["SkiResort.Hub.LOOK[Late]", "Fewer guests set out."],
  lookParking: ["SkiResort.Hub.LOOK[Parking]", "Tourists who drive cannot come."],
  lookReach: ["SkiResort.Hub.LOOK[Reach]", "Ski-day guests do not go there."],
  lookNoRoad: ["SkiResort.Hub.LOOK[NoRoad]", "Staff and guests need a way to it."],
  lookSignRoad: ["SkiResort.Hub.LOOK[SignRoad]", "Staff who drive to work cannot come."],
  lookDepotRoad: ["SkiResort.Hub.LOOK[DepotRoad]", "Its buses cannot leave."],
  lookDepotLine: ["SkiResort.Hub.LOOK[DepotLine]", "It costs upkeep and brings no guests."],
  lookDanger: ["SkiResort.Hub.LOOK[Danger]", "Trails without a ski patrol nearby close."],
  // the avalanche morning (MorningRow.tsx)
  mornBlast: ["SkiResort.Hub.MORNING[Blast]", "Send the patrol to blast"],
  mornBlastTip: ["SkiResort.Hub.MORNING[BlastTip]", "Explosives set off the avalanches before the first guests. This cannot be undone."],
  mornWait: ["SkiResort.Hub.MORNING[Wait]", "Let the snow settle"],
  mornWaitTip: ["SkiResort.Hub.MORNING[WaitTip]", "The trails open when the danger is low enough. This also happens without a choice."],
  mornLaterTip: ["SkiResort.Hub.MORNING[LaterTip]", "Some trails open later or not today."],
  mornOpen: ["SkiResort.Hub.MORNING[Open]", "Open the trails"],
  mornOpenTip: ["SkiResort.Hub.MORNING[OpenTip]", "The danger is low enough."],
  mornNotToday: ["SkiResort.Hub.MORNING[NotToday]", "not today"],
  mornClosed: ["SkiResort.Hub.MORNING[Closed]", "Stay closed today"],
  mornClosedTip: ["SkiResort.Hub.MORNING[ClosedTip]", "The trails can still open today."],
  mornWatch: ["SkiResort.Hub.MORNING[Watch]", "Watch"],
  mornHut: ["SkiResort.Hub.MORNING[Hut]", "Place a patrol hut"],
  mornBlastQuietTip: ["SkiResort.Hub.MORNING[BlastQuietTip]", "These trails then do not close for avalanche control today. This cannot be undone."],
  mornQuietOne: ["SkiResort.Hub.MORNING[QuietOne]", "1 trail will close for 2 hours later today."],
  mornQuietTitle: ["SkiResort.Hub.MORNING[QuietTitle]", "Avalanche danger rises today"],
  mornUsual: ["SkiResort.Hub.MORNING[Usual]", "Open as usual"],
  mornUsualTip: ["SkiResort.Hub.MORNING[UsualTip]", "The patrol closes these trails when the danger is Considerable."],
  // the revenue chart on the season page
  historyRevenueHead: ["SkiResort.Hub.HISTORY_SEASON[RevenueHead]", "Income and costs"],
  historyPassShareTip: ["SkiResort.Hub.HISTORY_SEASON[PassShareTip]", "Season pass money as a share of lift income: lift tickets plus season passes. Lodge spend and lessons are not lift income."],
  historyLastSeason: ["SkiResort.Hub.HISTORY[LastSeason]", "Last season"],
  historySeasonTotal: ["SkiResort.Hub.HISTORY[SeasonTotal]", "Season total"],
  historyEmpty: ["SkiResort.Hub.HISTORY[Empty]", "No month recorded yet. The first one closes at the end of this month."],
  historyUnlinked: ["SkiResort.Hub.HISTORY[Unlinked]", "Not linked keeps no history. Whole city shows every ski area."],
  historyPartial: ["SkiResort.Hub.HISTORY[Partial]", "Partial: counted for part of the month only"],
  historyPartialSeason: ["SkiResort.Hub.HISTORY[PartialSeason]", "Partial: some months are missing or partial"],
  historyCurrent: ["SkiResort.Hub.HISTORY[Current]", "So far this month"],
  historyCurrentSeason: ["SkiResort.Hub.HISTORY[CurrentSeason]", "So far this season"],
  historyGap: ["SkiResort.Hub.HISTORY[Gap]", "Nothing recorded"],
  /* the History heads name the last full month, never a past month on this month's page */
  historyHeadGuests: ["SkiResort.Hub.HISTORY_HEAD[Guests]", "Guests, last month"],
  historyHeadNet: ["SkiResort.Hub.HISTORY_HEAD[Net]", "Net, last month"],
  /* a chart head before its first whole month */
  historyNoData: ["SkiResort.Hub.HISTORY[NoData]", "No data yet"],
  historyTipYoy: ["SkiResort.Hub.HISTORY_TIP[Yoy]", "Year over year."],
  historyTipStaff: ["SkiResort.Hub.HISTORY_TIP[Staff]", "The game's bill for buildings and wages, at the rate when the month closed."],
  historyTipChart: ["SkiResort.Hub.HISTORY_TIP[Chart]", "Faded bars are partial months. Hatched slots recorded nothing."],
  // the Resort Planner tool (code name Quick runs, in QuickRunsControls.tsx and the BuildStrip.tsx planner tile)
  quickTool: ["SkiResort.Hub.QUICK_TOOL", "Resort Planner"],
  quickToolTip: ["SkiResort.Hub.QUICK_TOOL_TIP", "Outline a region and get a plan of trails, cat tracks and lifts to pick from."],
  // the planner's step strip (QuickRunsControls.tsx StepStrip), in PLANNER_STEPS order
  quickStepRegion: ["SkiResort.Hub.QUICK_STEP[Region]", "Region"],
  quickStepScan: ["SkiResort.Hub.QUICK_STEP[Scan]", "Scan"],
  quickStepBuild: ["SkiResort.Hub.QUICK_STEP[Build]", "Build trails"],
  quickStepTrees: ["SkiResort.Hub.QUICK_STEP[Trees]", "Trees"],
  quickStepLifts: ["SkiResort.Hub.QUICK_STEP[Lifts]", "Lifts"],
  quickStepTipTrees: ["SkiResort.Hub.QUICK_STEP_TIP[Trees]", "A lift line clears the trees in its path when it builds. Trees planted after it grow back into the line."],
  quickStepTipLifts: ["SkiResort.Hub.QUICK_STEP_TIP[Lifts]", "Lifts that need a hand fit open in the lift tool after the others. The planner opens again when the lifts are done."],
  catTrackSkiWay: ["SkiResort.Hub.CAT_TRACK_SKI_WAY", "Dig only"],
  catTrackSkiWayTip: ["SkiResort.Hub.CAT_TRACK_SKI_WAY_TIP", "Cuts into the uphill side and never fills, so no dirt spills downhill."],
  catTrackEvenSlope: ["SkiResort.Hub.CAT_TRACK_EVEN_SLOPE", "Even slope"],
  catTrackEvenSlopeTip: ["SkiResort.Hub.CAT_TRACK_EVEN_SLOPE_TIP", "The track has one slope from end to end. Off: it follows the ground."],
  /* the Runs tab's Slope colors chip; the tip follows the run grading */
  slopeOverlay: ["SkiResort.Hub.SLOPE_OVERLAY", "Slope colors"],
  quickUnavailable: ["SkiResort.Hub.QUICK_UNAVAILABLE", "The Resort Planner is not available right now."],
  quickScan: ["SkiResort.Hub.QUICK_SCAN", "Scan"],
  quickBuild: ["SkiResort.Hub.QUICK_BUILD", "Build"],
  quickBuildTip: ["SkiResort.Hub.QUICK_BUILD_TIP", "Builds the trails and cat tracks not grayed out. Refused when the city cannot pay for trails and lifts together."],
  quickUndo: ["SkiResort.Hub.QUICK_UNDO", "Undo"],
  quickUndoTip: ["SkiResort.Hub.QUICK_UNDO_TIP", "Removes the last build and refunds its cost. Right click never removes built trails."],
  quickPlan0: ["SkiResort.Hub.QUICK_PLAN[First]", "First winter"],
  quickPlan1: ["SkiResort.Hub.QUICK_PLAN[Growing]", "Growing resort"],
  quickPlan2: ["SkiResort.Hub.QUICK_PLAN[Whole]", "Whole mountain"],
  quickPlanTip: ["SkiResort.Hub.QUICK_PLAN_TIP", "For lifts and trails together."],
  quickPlanEdited: ["SkiResort.Hub.QUICK_PLAN_EDITED", "Picking a plan drops your changes."],
  quickPlanTooDear: ["SkiResort.Hub.QUICK_PLAN_TOO_DEAR", "More than the city has."],
  quickKindsCaption: ["SkiResort.Hub.QUICK_KINDS", "Features"],
  quickKindNatural: ["SkiResort.Hub.QUICK_KIND[Natural]", "Leave black trails natural"],
  quickKindSnowmaking: ["SkiResort.Hub.QUICK_KIND[Snowmaking]", "Snowmaking near the base"],
  quickKindNight: ["SkiResort.Hub.QUICK_KIND[Night]", "Light the two lowest"],
  quickKindNaturalTip: ["SkiResort.Hub.QUICK_KIND_TIP[Natural]", "Black and harder trails stay ungroomed: no grooming fee or upkeep. Every other trail is groomed."],
  quickKindSnowmakingTip: ["SkiResort.Hub.QUICK_KIND_TIP[Snowmaking]", "Green trails that reach the base get snow guns."],
  quickKindNightTip: ["SkiResort.Hub.QUICK_KIND_TIP[Night]", "Up to two base trails, blue or easier with the lowest tops, get snow guns and lights."],
  quickRegionOver: ["SkiResort.Hub.QUICK_REGION_OVER", "The region is larger than the limit shown above."],
  quickBuilding: ["SkiResort.Hub.QUICK_BUILDING", "Building cat tracks, then trails."],
  quickStop: ["SkiResort.Hub.QUICK_STOP", "Stop"],
  quickStopTip: ["SkiResort.Hub.QUICK_STOP_TIP", "Stops after the part in progress. What is built stays. Undo removes it."],
  quickTreesCaption: ["SkiResort.Hub.QUICK_TREES", "Trees"],
  quickTrees: ["SkiResort.Hub.QUICK_TREES_TOGGLE", "Tree filler"],
  quickTreesTip: ["SkiResort.Hub.QUICK_TREES_TIP", "Fill the outlined region with trees up to the tree line, around the trails."],
  quickPlant: ["SkiResort.Hub.QUICK_PLANT", "Plant"],
  quickPlantTip: ["SkiResort.Hub.QUICK_PLANT_TIP", "Plants a few thousand at a time and removes trees a lower density or tree line no longer wants."],
  quickTreesUndo: ["SkiResort.Hub.QUICK_TREES_UNDO", "Undo trees"],
  quickTreesUndoTip: ["SkiResort.Hub.QUICK_TREES_UNDO_TIP", "Removes the last planting. Right click never removes planted trees."],
  quickTreeLine: ["SkiResort.Hub.QUICK_TREE_LINE", "Tree line"],
  quickTreeLineTip: ["SkiResort.Hub.QUICK_TREE_LINE_TIP", "Trees grow up to this height. The default is where the wild trees nearby stop."],
  quickTreeLineNone: ["SkiResort.Hub.QUICK_TREE_LINE_NONE", "Above the slope"],
  quickLower: ["SkiResort.Hub.QUICK_LOWER", "Lower"],
  quickHigher: ["SkiResort.Hub.QUICK_HIGHER", "Higher"],
  quickGroup0: ["SkiResort.Hub.QUICK_GROUP[Conifer]", "Conifer"],
  quickGroup1: ["SkiResort.Hub.QUICK_GROUP[Deciduous]", "Deciduous"],
  quickGroup2: ["SkiResort.Hub.QUICK_GROUP[Palm]", "Palm"],
  quickGroup3: ["SkiResort.Hub.QUICK_GROUP[All]", "All trees"],
  quickSpeciesCaption: ["SkiResort.Hub.QUICK_SPECIES", "Species"],
  quickSpeciesGroup: ["SkiResort.Hub.QUICK_SPECIES_GROUP", "The whole group"],
  quickSpeciesTip: ["SkiResort.Hub.QUICK_SPECIES_TIP", "One step before the first species: the whole group."],
  quickTreeDensity: ["SkiResort.Hub.QUICK_TREE_DENSITY", "Density"],
  /* Resort Planner v2: the toggles' tips, the proposal note and the "plan around" hint (the formats are in HUB_FMT). */
  quickAroundLift: ["SkiResort.Tooltip.QUICK_AROUND_LIFT", "Click a lift station to plan trails around it"],
  quickLiftIdPinned: ["SkiResort.Tooltip.QUICK_LIFT_ID_PINNED", "Existing lift"],
  /** The plan row of the runs no lift starts (the map label's text) */
  quickOtherRuns: ["SkiResort.Label.PLAN_OTHER", "Other trails"],
  /* the plan sheet's lifts block, the texts without a placeholder (the formats are in HUB_FMT, the reasons in SENT_KEYS) */
  quickLiftsBuild: ["SkiResort.Hub.QUICK_LIFTS_BUILD", "Build lifts"],
  quickLiftsBuildTip: ["SkiResort.Hub.QUICK_LIFTS_BUILD_TIP", "Builds the lifts switched on, lowest first. Skips lifts the city cannot afford. Lines needing hand-fitted towers open in the lift tool."],
  quickLiftBuild: ["SkiResort.Hub.QUICK_LIFT_BUILD", "Build"],
  quickLiftBuildTip: ["SkiResort.Hub.QUICK_LIFT_BUILD_TIP", "Place both stations and build the line of this lift."],
  quickLiftsStopTip: ["SkiResort.Hub.QUICK_LIFTS_STOP_TIP", "Stop after the lift in progress. Lifts built so far stay."],
  quickLiftsClear: ["SkiResort.Hub.QUICK_LIFTS_CLEAR", "Clear list"],
  quickLiftsClearTip: ["SkiResort.Hub.QUICK_LIFTS_CLEAR_TIP", "Remove the lifts from this list. Stations and lines already built stay."],
  quickLiftProposed: ["SkiResort.Tooltip.QUICK_LIFT_STATE[Proposed]", "Not built yet"],
  quickLiftOff: ["SkiResort.Tooltip.QUICK_LIFT_STATE[Off]", "Switched off in the plan"],
  quickLiftQueued: ["SkiResort.Tooltip.QUICK_LIFT_STATE[Queued]", "Waiting for its turn"],
  quickLiftBuilding: ["SkiResort.Tooltip.QUICK_LIFT_STATE[Building]", "Building now: stations, then the line"],
  quickLiftPlaced: ["SkiResort.Tooltip.QUICK_LIFT_STATE[StationsPlaced]", "Stations placed, no line yet"],
  quickLiftBuilt: ["SkiResort.Tooltip.QUICK_LIFT_STATE[Built]", "Built"],
  quickLiftsNextOne: ["SkiResort.Hub.QUICK_LIFTS_NEXT[One]", "Next: a road or a wire with power for the base station"],
  quickLiftNeedSupply: ["SkiResort.Hub.QUICK_LIFT_NEED[Supply]", "Its base station has no road and no wire."],
  quickLiftNeedPower: ["SkiResort.Hub.QUICK_LIFT_NEED[Power]", "Its base station gets no power."],
  quickLiftFlagged: ["SkiResort.Tooltip.QUICK_LIFT_FIT[Flagged]", "Builds, with one tower over its limit"],
  quickLiftWaits: ["SkiResort.Tooltip.QUICK_LIFT_FIT[Waits]", "Towers need fitting by hand"],
  /* Old-run conversion: the conversion card and its notice line */
  convertTitle: ["SkiResort.Hub.CONVERT_CARD[Title]", "Runs from an older version"],
  convertTip: ["SkiResort.Hub.CONVERT_CARD[Tip]", "Painted runs become trails and bowls. The old runs stay on the map, out of service, until you keep the trails or undo the conversion."],
  convertCarry: ["SkiResort.Hub.CONVERT_CARD[Carry]", "Each run keeps its name, rating, snow, glade trees and the fees you paid. Cat tracks stay graded."],
  convertFrozen: ["SkiResort.Hub.CONVERT_CARD[Frozen]", "Until you choose, the old runs earn nothing and draw no skiers."],
  convertBackup: ["SkiResort.Hub.CONVERT_CARD[Backup]", "A backup save is written before anything changes."],
  convertBackupFailed: ["SkiResort.Hub.CONVERT_CARD[BackupFailed]", "The backup save failed. Nothing changed."],
  convertSaving: ["SkiResort.Hub.CONVERT_CARD[Saving]", "Writing the backup save."],
  convertMap: ["SkiResort.Hub.CONVERT_CARD[Map]", "On the map: green one trail, blue a trail with branches, violet a bowl, red cannot convert."],
  convertReview: ["SkiResort.Hub.CONVERT_CARD[Review]", "The trails are built. The old runs stay out of service and cannot be bulldozed."],
  convertKeepTip: ["SkiResort.Hub.CONVERT_CARD[KeepTip]", "The old runs are deleted. Runs that could not convert pay back everything they paid."],
  convertUndoTip: ["SkiResort.Hub.CONVERT_CARD[UndoTip]", "Deletes the new trails. The old runs return, out of service until converted. Trail-edit money since the conversion is settled both ways."],
  convertRun: ["SkiResort.Hub.CONVERT_CARD[Run]", "Convert"],
  convertRunNoBackup: ["SkiResort.Hub.CONVERT_CARD[RunNoBackup]", "Convert without a backup"],
  convertKeep: ["SkiResort.Hub.CONVERT_CARD[Keep]", "Keep trails"],
  convertUndo: ["SkiResort.Hub.CONVERT_CARD[Undo]", "Undo conversion"],
  convertLater: ["SkiResort.Hub.CONVERT_CARD[Later]", "Decide later"],
  /* the notice button (an action, not a state: it opens the card) */
  convertLineOffer: ["SkiResort.Hub.CONVERT_LINE[Offer]", "Convert old runs"],
  convertLineReview: ["SkiResort.Hub.CONVERT_LINE[Review]", "Keep or undo the converted runs"],
  convertRefused: ["SkiResort.Hub.CONVERT_CARD[Refused]", "Old runs stay until you keep the trails or undo the conversion."],
  convertUndone: ["SkiResort.Hub.CONVERT_CARD[Undone]", "Conversion undone."],
  convertLineOpen: ["SkiResort.Hub.CONVERT_LINE[Open]", "Open"],
  convertLineDismiss: ["SkiResort.Hub.CONVERT_LINE[Dismiss]", "Dismiss"],
  /* the trail tool rows, a trail's rows, the trail map, the lift rows' last ride */
  dockShape: ["SkiResort.Hub.DOCK[Shape]", "Shape"],
  dockPark: ["SkiResort.Hub.DOCK[Park]", "Park"],
  dockRoad: ["SkiResort.Hub.DOCK[Road]", "Graded road"],
  dockRoadTip: ["SkiResort.Hub.DOCK[RoadTip]", "A cat track: cut and filled to a gentle slope. Counts as a quarter trail."],
  dockStep: ["SkiResort.Hub.DOCK[Step]", "Step"],
  dockTowers: ["SkiResort.Hub.DOCK[Towers]", "Towers"],
  dockWidth: ["SkiResort.Hub.DOCK[Width]", "Width"],
  dockType: ["SkiResort.Hub.DOCK[Type]", "Type"],   // the Lifts family's Type row (the chips read LIFT_TYPE)
  dockTarget: ["SkiResort.Hub.DOCK[Target]", "Target"],
  dockFeature: ["SkiResort.Hub.DOCK[Feature]", "Feature"],
  dockTrail: ["SkiResort.Hub.DOCK[Trail]", "Trail"],
  // the dock's short draw labels (the game's "Electricity Consumption" shrank to a tiny font in a dock cell)
  dockPower: ["SkiResort.Hub.DOCK[Power]", "Electricity"],
  dockWater: ["SkiResort.Hub.DOCK[Water]", "Water"],
  dockGarbage: ["SkiResort.Hub.DOCK[Garbage]", "Garbage"],
  dockSnapping: ["SkiResort.Hub.DOCK[Snapping]", "Snapping"],
  dockSnappingTip: ["SkiResort.Hub.DOCK[SnappingTip]", "Trail ends meet lift stations and nearby trails. Off: new strokes join only each other."],
  dockDirect: ["SkiResort.Hub.DOCK[Direct]", "Build on release"],
  dockDirectTip: ["SkiResort.Hub.DOCK[DirectTip]", "A trail is built and paid when you let go. Off: strokes wait for Create."],
  /* the bar of the picked trail */
  dockSplit: ["SkiResort.Hub.DOCK[Split]", "Split"],
  dockCut: ["SkiResort.Hub.DOCK[Cut]", "Cut"],
  dockPoint: ["SkiResort.Hub.DOCK[Point]", "Add point"],
  dockDelete: ["SkiResort.Hub.DOCK[DeletePicked]", "Delete"],
  dockSigns: ["SkiResort.Hub.DOCK[SignsTip]", "A new trail gets signs at its junctions."],
  dockDifficulty: ["SkiResort.Hub.DOCK[Difficulty]", "Difficulty"],   // the Signs dock's rows
  dockHazard: ["SkiResort.Hub.DOCK[Hazard]", "Hazard"],
  dockParkTip: ["SkiResort.Hub.DOCK[ParkTip]", "Jumps, rails and pipes, on a groomed trail."],
  // the pending trail's Create and Cancel cells, and why Create is off (C# DrawRun.pendingBlock; money reads
  // mergeCardNoMoney; a stroke too long or not finite has no tip, the cursor tooltip says it)
  dockCreate: ["SkiResort.Hub.DOCK[Create]", "Create"],
  dockCancel: ["SkiResort.Hub.DOCK[Cancel]", "Cancel"],
  dockCreateShort: ["SkiResort.Hub.DOCK[CreateShort]", "Too short"],
  /* a drawn trail across a highway or a major road (C# TrailRules REFUSE_HIGHWAY) */
  dockCreateHighway: ["SkiResort.Hub.DOCK[CreateHighway]", "Crosses a highway"],
  /* a drawn trail partly on a map tile the city does not own (C# CityLand REFUSE_LAND) */
  dockCreateLand: ["SkiResort.Hub.DOCK[CreateLand]", "Leaves the city limits"],
  /* the small card while a tool runs (ToolCard.tsx) */
  cardFull: ["SkiResort.Hub.TOOL_CARD[Full]", "Full panel"],
  cardSmall: ["SkiResort.Hub.TOOL_CARD[Small]", "Small panel"],
  whyLong: ["SkiResort.Hub.TOOL_WHY[Long]", "The trail is too long"],
  whyShape: ["SkiResort.Hub.TOOL_WHY[Shape]", "This stroke gives no trail"],
  whyNoSign: ["SkiResort.Hub.TOOL_WHY[NoSign]", "No Welcome Sign is near enough"],
  whyLow: ["SkiResort.Hub.TOOL_WHY[Low]", "A part hangs too low"],
  whySteep: ["SkiResort.Hub.TOOL_WHY[Steep]", "A part is too steep for this lift"],
  whyHigh: ["SkiResort.Hub.TOOL_WHY[High]", "A part runs too high"],
  whyBand: ["SkiResort.Hub.TOOL_WHY[Band]", "A part is too low or high for the bars"],
  whyTower: ["SkiResort.Hub.TOOL_WHY[Tower]", "One tower is past its limits, the lift still runs"],
  dockFamilyEmpty: ["SkiResort.Hub.DOCK[FamilyEmpty]", "Nothing to build in this group yet."],
  /* the build half's lead on its top hairline (the family row's names repeat the view tiles' words) */
  buildLead: ["SkiResort.Hub.BUILD_LEAD", "Build"],
  drawShapeTrail: ["SkiResort.Hub.DRAW_SHAPE[Trail]", "Trail"],
  drawShapeBowl: ["SkiResort.Hub.DRAW_SHAPE[Bowl]", "Bowl"],
  drawShapeTrailTip: ["SkiResort.Hub.DRAW_SHAPE[TrailTip]", "A trail follows a center line at a set width."],
  trailBowlNote: ["SkiResort.Hub.TRAIL_PROPS[BowlNote]", "A bowl has no grooming, snow guns or lights."],
  trailPropsGroomedTip: ["SkiResort.Hub.TRAIL_PROPS[GroomedTip]", "A natural trail carries no snow guns or lights."],
  trailPropsNeedsGroomed: ["SkiResort.Hub.TRAIL_PROPS[NeedsGroomed]", "Snow guns and lights need a groomed trail."],
  trailRowGroomedCatTrack: ["SkiResort.Hub.TRAIL_ROW[GroomedCatTrack]", "A cat track is groomed while its snow guns run."],   // the row's Groomed toggle on a cat track
  trailSigns: ["SkiResort.Hub.TRAIL_SIGNS", "Signs"],
  trailSignsTip: ["SkiResort.Hub.TRAIL_SIGNS_TIP", "Junction signs, difficulty markers and a board at the bottom, plus edge poles on groomed trails and cat tracks."],
  trailSignsBowl: ["SkiResort.Hub.TRAIL_SIGNS_TIP[Bowl]", "A bowl carries no signs."],
  // The picked trail's Closed check (FlagClosed); the word is also the trail row's tooltip line
  trailClosed: ["SkiResort.Hub.TRAIL_CLOSED", "Closed"],
  trailClose: ["SkiResort.Hub.TRAIL_CLOSE", "Close trail"],
  trailClosedTip: ["SkiResort.Hub.TRAIL_CLOSED_TIP", "Skiers do not enter it. Saved with the city."],
  trailPropsSpacing: ["SkiResort.Hub.TRAIL_PROPS[Spacing]", "To change how many stand along the edges, set Guns and lights along trails in Options."],
  trailEdit: ["SkiResort.Hub.TRAIL_EDIT", "Edit"],
  trailUndo: ["SkiResort.Hub.TRAIL_UNDO", "Undo"],
  trailGround: ["SkiResort.Hub.TRAIL_GROUND", "Ground"],
  trailGroundAsIs: ["SkiResort.Hub.TRAIL_GROUND[AsIs]", "As it is"],
  trailGroundAsIsTip: ["SkiResort.Hub.TRAIL_GROUND[AsIsTip]", "The graded ground stays. Unpaid snow guns and lights go off."],
  trailGroundRefused: ["SkiResort.Hub.TRAIL_GROUND[Refused]", "The trail was not graded."],
  trailJoinEnd: ["SkiResort.Hub.TRAIL_JOIN_END", "Connect"],
  trailJoinEndWhy: ["SkiResort.Hub.TRAIL_JOIN_END_TIP[Why]", "Skiers change trails only where the trails meet."],
  trailJoinEndTip: ["SkiResort.Hub.TRAIL_JOIN_END_TIP", "Free."],
  trailJoinRefused: ["SkiResort.Hub.TRAIL_JOIN_REFUSED", "The trail was not connected."],
  trailJoinPartly: ["SkiResort.Hub.TRAIL_JOIN_REFUSED[Partly]", "One end of the trail was connected, the other was not."],
  trailJoinWhyLand: ["SkiResort.Hub.TRAIL_JOIN_REFUSED[Land]", "The trail would leave the city limits. Buy the map tile first."],
  trailJoinWhyShape: ["SkiResort.Hub.TRAIL_JOIN_REFUSED[Shape]", "The trail cannot take the longer shape."],
  joinRefused: ["SkiResort.CatTrack.JOIN_REFUSED", "The cat track was not connected."],
  joinPartly: ["SkiResort.CatTrack.JOIN_PARTLY", "One end of the cat track was connected, the other was not."],
  joinWhyGuardTooLarge: ["SkiResort.CatTrack.GUARD_TOO_LARGE", "This track covers too much ground to grade. Use a shorter track."],
  joinWhyGuardRunShape: ["SkiResort.CatTrack.GUARD_RUN_SHAPE", "The track's edges touch. Spread the switchback legs apart or make the track narrower."],
  joinWhyGuardCrossingSteep: ["SkiResort.CatTrack.GUARD_CROSSING_STEEP", "The track crosses a trail where the ground is too steep for it. Cross somewhere more level."],
  joinWhyGuardCrossedRunBand: ["SkiResort.CatTrack.GUARD_CROSSED_RUN_BAND", "This crossing would change how hard the crossed trail is rated. Cross it somewhere else."],
  joinWhyGuardLot: ["SkiResort.CatTrack.GUARD_LOT", "The ground beside a building or station stays, which makes the track too steep there. Move it farther away or make it longer."],
  joinWhyGuardLotBank: ["SkiResort.CatTrack.GUARD_LOT_BANK", "The track would leave a cliff beside a building or station. Move it farther away."],
  joinWhyGuardLiftLine: ["SkiResort.CatTrack.GUARD_LIFT_LINE", "The track would fill the ground too close under a lift's rope. Cross where the rope is higher."],
  joinWhyGuardLiftTower: ["SkiResort.CatTrack.GUARD_LIFT_TOWER", "The track would move the ground at the foot of a lift tower. Move it clear."],
  joinWhyGuardWater: ["SkiResort.CatTrack.GUARD_WATER", "The track would be graded into water. Move it clear."],
  joinWhyGuardOffMap: ["SkiResort.CatTrack.GUARD_OFF_MAP", "The track leaves the map. Keep it inside the map."],
  joinWhyGuardCityLimits: ["SkiResort.CatTrack.GUARD_CITY_LIMITS", "The track leaves the city limits. Buy the map tile first."],
  joinWhyNoGrading: ["SkiResort.CatTrack.NO_GRADING", "Grading is not available on this map."],
  joinWhyTooSteepSpot: ["SkiResort.CatTrack.TOO_STEEP_SPOT", "Too steep at one spot. Move the track to more level ground there."],
  joinWhyTerrainUnread: ["SkiResort.CatTrack.TERRAIN_UNREAD", "The terrain could not be read. Try again."],
  joinWhyJoinHighway: ["SkiResort.CatTrack.JOIN_HIGHWAY", "The way there crosses a highway or a major road."],
  joinWhyJoinShape: ["SkiResort.CatTrack.JOIN_SHAPE", "The track cannot take the longer shape."],
  joinWhyJoinNone: ["SkiResort.CatTrack.JOIN_NONE", "No other trail is close enough to connect to."],
  joinWhyNoMoney: ["SkiResort.CatTrack.NO_MONEY", "The city does not have enough money."],
  joinWhyWriteFailed: ["SkiResort.CatTrack.WRITE_FAILED", "The terrain could not be changed, so nothing was graded. Try again."],
  trailJoinEndTrackTip: ["SkiResort.Hub.TRAIL_JOIN_END_TIP[CatTrack]", "Free. The end of the track is graded again to meet it."],
  trailDelete: ["SkiResort.Hub.TRAIL_DELETE", "Delete this trail"],
  trailDeleteTip: ["SkiResort.Hub.TRAIL_DELETE_TIP", "Everything it paid is refunded."],
  trailDeleteConfirm: ["SkiResort.Hub.TRAIL_DELETE_CONFIRM", "Click again to delete this trail."],
  /* a groomed trail's terrain park rows and the park mode's palette (RunPropControls ParkRows / ParkPalette) */
  trailPark: ["SkiResort.Hub.TRAIL_PARK", "Terrain park"],
  trailParkKeptOne: ["SkiResort.Hub.TRAIL_PARK_KEPT_ONE", "1 feature kept while off, not built and not billed"],
  trailParkUncountedNoLift: ["SkiResort.Hub.TRAIL_PARK_UNCOUNTED[NoLift]", "Not counted: no lift serves this trail"],
  parkWaitGuns: ["SkiResort.Hub.TRAIL_PARK_WAIT[Guns]", "Waits for snow guns on this trail"],
  trailParkUncountedClosed: ["SkiResort.Hub.TRAIL_PARK_UNCOUNTED[Closed]", "Not counted: the trail is closed"],
  trailParkTip: ["SkiResort.Hub.TRAIL_PARK_TIP", "Features stand while the trail has snow. Off keeps them, not built, not billed."],
  trailParkFeatures: ["SkiResort.Hub.TRAIL_PARK_FEATURES", "Features"],
  trailParkEditTip: ["SkiResort.Hub.TRAIL_PARK_EDIT_TIP", "Removed features are refunded in full."],
  trailParkAuto: ["SkiResort.Hub.TRAIL_PARK_AUTO", "Auto line"],
  trailParkAutoTip: ["SkiResort.Hub.TRAIL_PARK_AUTO_TIP", "Builds a line of features that fit the slope and difficulty."],
  trailParkClear: ["SkiResort.Hub.TRAIL_PARK_CLEAR", "Remove all"],
  trailParkClearTip: ["SkiResort.Hub.TRAIL_PARK_CLEAR_TIP", "Refunded in full."],
  parkFeatureKickerS: ["SkiResort.Hub.PARK_FEATURE[KICKER_S]", "Small kicker"],
  parkFeatureKickerM: ["SkiResort.Hub.PARK_FEATURE[KICKER_M]", "Medium kicker"],
  parkFeatureKickerL: ["SkiResort.Hub.PARK_FEATURE[KICKER_L]", "Large kicker"],
  parkFeatureRail: ["SkiResort.Hub.PARK_FEATURE[RAIL]", "Rail"],
  parkFeatureRailKink: ["SkiResort.Hub.PARK_FEATURE[RAIL_KINK]", "Kinked rail"],
  parkFeatureBox: ["SkiResort.Hub.PARK_FEATURE[BOX]", "Box"],
  parkFeatureBoxWide: ["SkiResort.Hub.PARK_FEATURE[BOX_WIDE]", "Wide box"],
  parkFeaturePipe: ["SkiResort.Hub.PARK_FEATURE[PIPE]", "Halfpipe"],
  mapOpen: ["SkiResort.Hub.TRAIL_MAP", "Trail map"],
  mapLegendLift: ["SkiResort.Hub.TRAIL_MAP_LEGEND[Lift]", "Lift"],
  // the place pictograms' words (the legend), in Pictos id order
  mapPlaceTickets: ["SkiResort.Hub.TRAIL_MAP_PLACE[Tickets]", "Tickets"],
  mapPlaceFood: ["SkiResort.Hub.TRAIL_MAP_PLACE[Food]", "Food"],
  mapPlaceSchool: ["SkiResort.Hub.TRAIL_MAP_PLACE[School]", "Ski school"],
  mapPlaceFirstAid: ["SkiResort.Hub.TRAIL_MAP_PLACE[FirstAid]", "First aid"],
  mapPlaceRestroom: ["SkiResort.Hub.TRAIL_MAP_PLACE[Restroom]", "Restrooms"],
  mapPlaceLodging: ["SkiResort.Hub.TRAIL_MAP_PLACE[Lodging]", "Lodging"],
  mapPlaceMedical: ["SkiResort.Hub.TRAIL_MAP_PLACE[Medical]", "Medical"],
  mapPlaceBus: ["SkiResort.Hub.TRAIL_MAP_PLACE[Bus]", "Bus"],
  mapPlaceTrain: ["SkiResort.Hub.TRAIL_MAP_PLACE[Train]", "Train"],
  mapPlaceParking: ["SkiResort.Hub.TRAIL_MAP_PLACE[Parking]", "Parking"],
  mapPlacePaidParking: ["SkiResort.Hub.TRAIL_MAP_PLACE[PaidParking]", "Paid parking"],
  mapLegendThin: ["SkiResort.Hub.TRAIL_MAP_LEGEND[Thin]", "Too thin to ski"],
  mapLegendIcy: ["SkiResort.Hub.TRAIL_MAP_LEGEND[Icy]", "Icy"],
  mapLegendPark: ["SkiResort.Hub.TRAIL_MAP_LEGEND[Park]", "Terrain park"],
  mapLegendGreen: ["SkiResort.Hub.TRAIL_MAP_LEGEND[Green]", "green"],
  mapLegendBlue: ["SkiResort.Hub.TRAIL_MAP_LEGEND[Blue]", "blue"],
  mapLegendRed: ["SkiResort.Hub.TRAIL_MAP_LEGEND[Red]", "red"],
  mapLegendBlack: ["SkiResort.Hub.TRAIL_MAP_LEGEND[Black]", "black"],
  mapLegendRoute: ["SkiResort.Hub.TRAIL_MAP_LEGEND[Route]", "ski route"],
  mapLegendNatural: ["SkiResort.Hub.TRAIL_MAP_LEGEND[Natural]", "Natural"],
  mapLegendClosed: ["SkiResort.Hub.TRAIL_MAP_LEGEND[Closed]", "Closed"],
  mapLegendBowl: ["SkiResort.Hub.TRAIL_MAP_LEGEND[Bowl]", "Bowl"],
  mapLegendForest: ["SkiResort.Hub.TRAIL_MAP_LEGEND[Forest]", "Forest"],
  mapLegendWater: ["SkiResort.Hub.TRAIL_MAP_LEGEND[Water]", "Water"],
  /* the paper frame */
  mapLegendEasy: ["SkiResort.Hub.TRAIL_MAP_LEGEND[Easy]", "Easy"],
  mapLegendMoreDifficult: ["SkiResort.Hub.TRAIL_MAP_LEGEND[MoreDifficult]", "More difficult"],
  mapLegendMostDifficult: ["SkiResort.Hub.TRAIL_MAP_LEGEND[MostDifficult]", "Most difficult"],
  mapLegendExperts: ["SkiResort.Hub.TRAIL_MAP_LEGEND[Experts]", "Experts only"],
  mapStatSummit: ["SkiResort.Hub.TRAIL_MAP_STAT[Summit]", "Summit"],
  mapStatBase: ["SkiResort.Hub.TRAIL_MAP_STAT[Base]", "Base"],
  mapStatVertical: ["SkiResort.Hub.TRAIL_MAP_STAT[Vertical]", "Vertical"],
  mapShareTip: ["SkiResort.Hub.TRAIL_MAP_STAT[ShareTip]", "Trails by rating"],
  mapNorth: ["SkiResort.Hub.TRAIL_MAP_NORTH", "N"],
  mapLoading: ["SkiResort.Hub.TRAIL_MAP_NOTE[Loading]", "Drawing the map"],
  mapEmpty: ["SkiResort.Hub.TRAIL_MAP_NOTE[Empty]", "No trails or lifts in this ski area yet."],
  mapPainting: ["SkiResort.Hub.TRAIL_MAP_NOTE[Painting]", "Painting the map"],
  mapViewPlan: ["SkiResort.Hub.TRAIL_MAP_VIEW[Plan]", "Plan"],
  mapViewPanorama: ["SkiResort.Hub.TRAIL_MAP_VIEW[Panorama]", "Panorama"],
  mapViewOff: ["SkiResort.Hub.TRAIL_MAP_VIEW[Off]", "The panorama could not be painted in this session. The plan still works."],
  mapViewWhole: ["SkiResort.Hub.TRAIL_MAP_VIEW[Whole]", "Whole mountain"],
  mapAreaEdit: ["SkiResort.Hub.TRAIL_MAP_AREA_EDIT[Open]", "Edit the map"],
  mapAreaName: ["SkiResort.Hub.TRAIL_MAP_AREA_EDIT[Name]", "Name"],
  mapAreaRename: ["SkiResort.Hub.TRAIL_MAP_AREA_EDIT[Rename]", "Rename"],
  mapAreaView: ["SkiResort.Hub.TRAIL_MAP_AREA_EDIT[View]", "View"],
  mapAreaLeft: ["SkiResort.Hub.TRAIL_MAP_AREA_EDIT[Left]", "Turn left"],
  mapAreaRight: ["SkiResort.Hub.TRAIL_MAP_AREA_EDIT[Right]", "Turn right"],
  mapAreaPoster: ["SkiResort.Hub.TRAIL_MAP_AREA_EDIT[Poster]", "Poster"],
  mapAreaPicture: ["SkiResort.Hub.TRAIL_MAP_AREA_EDIT[Picture]", "Picture"],
  mapAreaLift: ["SkiResort.Hub.TRAIL_MAP_AREA_EDIT[Lift]", "Lift"],
  mapAreaArea: ["SkiResort.Hub.TRAIL_MAP_AREA_EDIT[Area]", "Area"],
  mapAreaReset: ["SkiResort.Hub.TRAIL_MAP_AREA_EDIT[Reset]", "Reset all areas"],
  mapAreaDone: ["SkiResort.Hub.TRAIL_MAP_AREA_EDIT[Done]", "Done"],
  mapStyle: ["SkiResort.Hub.TRAIL_MAP_STYLE[Style]", "Art style"],
  mapStyle0: ["SkiResort.Hub.TRAIL_MAP_STYLE[0]", "Classic"],
  mapStyle1: ["SkiResort.Hub.TRAIL_MAP_STYLE[1]", "Alpine"],
  mapStyle2: ["SkiResort.Hub.TRAIL_MAP_STYLE[2]", "Watercolor"],
  mapAreaLook0: ["SkiResort.Hub.TRAIL_MAP_AREA_LOOK[0]", "Looking north"],
  mapAreaLook1: ["SkiResort.Hub.TRAIL_MAP_AREA_LOOK[1]", "Looking northeast"],
  mapAreaLook2: ["SkiResort.Hub.TRAIL_MAP_AREA_LOOK[2]", "Looking east"],
  mapAreaLook3: ["SkiResort.Hub.TRAIL_MAP_AREA_LOOK[3]", "Looking southeast"],
  mapAreaLook4: ["SkiResort.Hub.TRAIL_MAP_AREA_LOOK[4]", "Looking south"],
  mapAreaLook5: ["SkiResort.Hub.TRAIL_MAP_AREA_LOOK[5]", "Looking southwest"],
  mapAreaLook6: ["SkiResort.Hub.TRAIL_MAP_AREA_LOOK[6]", "Looking west"],
  mapAreaLook7: ["SkiResort.Hub.TRAIL_MAP_AREA_LOOK[7]", "Looking northwest"],
  /* the areas' automatic names (written by C#, mirrored for the locale gates) */
  mapAreaMain: ["SkiResort.Hub.TRAIL_MAP_AREA[Main]", "Main base"],
  mapAreaUpper: ["SkiResort.Hub.TRAIL_MAP_AREA[Upper]", "Upper mountain"],
  mapAreaSummit: ["SkiResort.Hub.TRAIL_MAP_AREA[Summit]", "Summit"],
  /* Save as picture (the rest of the poster's words are written by C#; mirrored here for the locale gates) */
  mapExport: ["SkiResort.Hub.TRAIL_MAP_EXPORT", "Save as picture"],
  mapExportTip: ["SkiResort.Hub.TRAIL_MAP_EXPORT_TIP", "Saves a PNG at the chosen size in the Screenshots folder."],
  mapExportScreen: ["SkiResort.Hub.TRAIL_MAP_EXPORT_SIZE[Screen]", "Screen"],
  mapExportScreenTip: ["SkiResort.Hub.TRAIL_MAP_EXPORT_SIZE_TIP[Screen]", "The size of the game window."],
  mapExportPoster: ["SkiResort.Hub.TRAIL_MAP_EXPORT_SIZE[Poster]", "Poster"],
  mapExportPosterTip: ["SkiResort.Hub.TRAIL_MAP_EXPORT_SIZE_TIP[Poster]", "4096 by 2560 pixels, with a band below the painting: the stats, the map key, the lifts and the trails."],
  mapExportNoLabels: ["SkiResort.Hub.TRAIL_MAP_EXPORT_NO_LABELS", "No labels"],
  mapExportNoLabelsTip: ["SkiResort.Hub.TRAIL_MAP_EXPORT_NO_LABELS_TIP", "Only the painting: no names, no compass, no band."],
  mapExportSaving: ["SkiResort.Hub.TRAIL_MAP_EXPORT_NOTE[Saving]", "Saving the picture"],
  mapExportFailFolder: ["SkiResort.Hub.TRAIL_MAP_EXPORT_NOTE[FailFolder]", "The Screenshots folder could not be written. Nothing was saved."],
  mapExportFail: ["SkiResort.Hub.TRAIL_MAP_EXPORT_NOTE[Fail]", "The picture could not be made. Nothing was saved."],
  mapExportArea: ["SkiResort.Hub.TRAIL_MAP_EXPORT_AREA", "Ski area"],
  mapExportSafety: ["SkiResort.Hub.TRAIL_MAP_EXPORT_SAFETY", "Stay off closed trails."],
  mapExportHeadStats: ["SkiResort.Hub.TRAIL_MAP_EXPORT_HEAD[Stats]", "Mountain stats"],
  mapExportHeadKey: ["SkiResort.Hub.TRAIL_MAP_EXPORT_HEAD[Key]", "Map key"],
  mapExportHeadLifts: ["SkiResort.Hub.TRAIL_MAP_EXPORT_HEAD[Lifts]", "Lifts"],
  mapExportHeadType: ["SkiResort.Hub.TRAIL_MAP_EXPORT_HEAD[Type]", "Type"],
  mapExportHeadTrail: ["SkiResort.Hub.TRAIL_MAP_EXPORT_HEAD[Trail]", "Trail"],
  mapExportHeadTop: ["SkiResort.Hub.TRAIL_MAP_EXPORT_HEAD[Top]", "Top"],
  mapExportHeadBottom: ["SkiResort.Hub.TRAIL_MAP_EXPORT_HEAD[Bottom]", "Bottom"],
  mapExportHeadDrop: ["SkiResort.Hub.TRAIL_MAP_EXPORT_HEAD[Drop]", "Drop"],
  mapExportOtherSheet: ["SkiResort.Hub.TRAIL_MAP_EXPORT_HEAD[OtherSheet]", "The trail list is a picture of its own."],
  liftLastRideTip: ["SkiResort.Hub.LIFT_LAST_RIDE_TIP", "Day skiers board until then. A long lift stops earlier: its last ride ends within an hour of closing."],
  /* skier levels, the Today card, the Welcome Sign fold */
  pageGuestsSkiers: ["SkiResort.Hub.PAGE_NAME[Guests.Skiers]", "Skiers today"],
  pageGuestsResidentSkiers: ["SkiResort.Hub.PAGE_NAME[Guests.ResidentSkiers]", "Residents on skis"],
  pageToday: ["SkiResort.Hub.PAGE_NAME[Today]", "Today"],
  pageTodayEvents: ["SkiResort.Hub.PAGE_NAME[Today.Events]", "Events"],
  guestsGroupSkiers: ["SkiResort.Hub.GUESTS_GROUP[Skiers]", "Skiers today"],
  guestsGroupResidentSkiers: ["SkiResort.Hub.GUESTS_GROUP[ResidentSkiers]", "City residents who ski"],
  skiersTipHeader: ["SkiResort.Hub.SKIERS_TIP[Header]", "Different guests who rode a lift of this ski area today, counted at their first ride. Each counts once, at the level they ski."],
  skiersTipGuests: ["SkiResort.Hub.SKIERS_TIP[Guests]", "The Guests tile counts the whole month, and visitors who do not ski."],
  skiersNoteSinceLoad: ["SkiResort.Hub.SKIERS_NOTE_SINCE_LOAD", "Counted since the game was loaded."],
  skierLevelBeginner: ["SkiResort.Hub.SKIER_LEVEL[Beginner]", "Beginner"],
  skierLevelIntermediate: ["SkiResort.Hub.SKIER_LEVEL[Intermediate]", "Intermediate"],
  skierLevelAdvanced: ["SkiResort.Hub.SKIER_LEVEL[Advanced]", "Advanced"],
  skierLevelExpert: ["SkiResort.Hub.SKIER_LEVEL[Expert]", "Expert"],
  skiersRowBoarders: ["SkiResort.Hub.SKIERS_ROW[Boarders]", "Snowboarders"],
  skiersTipBoarders: ["SkiResort.Hub.SKIERS_TIP[Boarders]", "About one skier in four rides a snowboard, for life."],
  skiersTipResidents: ["SkiResort.Hub.SKIERS_TIP[Residents]", "Skiers who live in your city. They keep what they learn: lessons and ski days raise their level over the seasons."],
  skiersTipTourists: ["SkiResort.Hub.SKIERS_TIP[Tourists]", "Skiers on a visit. Their level does not change."],
  skiersMissingHead: ["SkiResort.Hub.SKIERS_MISSING[Head]", "Missing:"],
  skiersMissingGreen: ["SkiResort.Hub.SKIERS_MISSING[Green]", "a <icon:green> trail from a lift top"],
  skiersMissingBlue: ["SkiResort.Hub.SKIERS_MISSING[Blue]", "a <icon:blue> trail from a lift top"],
  skiersMissingBlack: ["SkiResort.Hub.SKIERS_MISSING[Black]", "a <icon:black> trail from a lift top"],
  skiersMissingDblack: ["SkiResort.Hub.SKIERS_MISSING[Dblack]", "a <icon:dblack> trail from a lift top"],
  skiersTipResidentHeader: ["SkiResort.Hub.SKIERS_TIP[ResidentHeader]", "Whole city: residents who skied at least one day, at any ski area."],
  skiersRowSeasonSkied: ["SkiResort.Hub.SKIERS_ROW[SeasonSkied]", "Skied this season"],
  skiersTipSeasonSkied: ["SkiResort.Hub.SKIERS_TIP[SeasonSkied]", "Residents who finished at least one ski day this ski season."],
  skiersRowSeasonLessons: ["SkiResort.Hub.SKIERS_ROW[SeasonLessons]", "Took a lesson this season"],
  skiersTipSeasonLessons: ["SkiResort.Hub.SKIERS_TIP[SeasonLessons]", "Residents who took at least one ski school lesson this season. A lesson raises a level faster than ski days."],
  skiersTipNoSchool: ["SkiResort.Hub.SKIERS_TIP[NoSchool]", "To teach residents, build a ski school."],
  skiersRowMovedUp: ["SkiResort.Hub.SKIERS_ROW[MovedUp]", "Moved up a level"],
  skiersTipMovedUp: ["SkiResort.Hub.SKIERS_TIP[MovedUp]", "Residents who now ski at least one level above where they started."],
  skiersRowLocal: ["SkiResort.Hub.SKIERS_ROW[Local]", "Grew up here"],
  skiersTipLocal: ["SkiResort.Hub.SKIERS_TIP[Local]", "Born in your city while it had a ski area. They start as beginners and learn at the ski school."],
  riderTipLocal: ["SkiResort.Hub.RIDER_TIP[Local]", "Grew up here."],
  todayTitle: ["SkiResort.Hub.TODAY[Title]", "Today on the mountain"],
  todayLifts: ["SkiResort.Hub.TODAY[Lifts]", "Lifts"],
  todayAllRunning: ["SkiResort.Hub.TODAY[AllRunning]", "All open"],
  todayLiftsClosed: ["SkiResort.Hub.TODAY[LiftsClosed]", "Closed"],
  todayLiftsNight: ["SkiResort.Hub.TODAY[LiftsNight]", "Closed for the night"],
  todayTipLifts: ["SkiResort.Hub.TODAY_TIP[Lifts]", "A lift stops without power or with a missing section. A lift you close counts as closed, not stopped."],
  todayLastRide: ["SkiResort.Hub.TODAY[LastRide]", "Last ride"],
  todayTipLastRide: ["SkiResort.Hub.TODAY_TIP[LastRide]", "Latest boarding of a day skier. A long lift stops boarding earlier."],
  /* The clock row while a lift runs ("Lifts close") and while closed for the night before any ride ("Lifts open") */
  todayTipLiftsClose: ["SkiResort.Hub.TODAY_TIP[LiftsClose]", "A long lift stops boarding earlier: its row shows its own time."],
  todayLiftsOpen: ["SkiResort.Hub.TODAY[LiftsOpen]", "Lifts open"],
  /* hubRules.closedSeasonLine: the old runs of a 1.0 save wait for the conversion in the open season; the open season
     with no open trail waits for snow, never summer */
  statusLineConvert: ["SkiResort.Hub.CONVERT_LINE[Status]", "Closed · old runs wait for conversion"],
  todayConvert: ["SkiResort.Hub.CONVERT_LINE[Today]", "The old runs stay closed until they are converted."],
  statusLineSnow: ["SkiResort.Hub.STATUS_LINE_SNOW", "Closed: waiting for snow"],
  todayWinterClosed: ["SkiResort.Hub.TODAY[WinterClosed]", "The trails wait for snow. Each opens in the morning."],
  todayWinterPump: ["SkiResort.Hub.TODAY[WinterPump]", "Pump houses make snow in cold air."],
  todayWinterTram: ["SkiResort.Hub.TODAY[WinterTram]", "Only sightseeing lifts are open. The trails wait for snow."],
  todayTipLiftsOpen: ["SkiResort.Hub.TODAY_TIP[LiftsOpen]", "The first chair of the day."],
  /* the sunset rule (ResortLive.unlitCloseMin) */
  todayUnlitClose: ["SkiResort.Hub.TODAY[UnlitClose]", "Unlit trails close"],
  todayNoDaylight: ["SkiResort.Hub.TODAY[NoDaylight]", "No daylight"],
  todayTipUnlitClose: ["SkiResort.Hub.TODAY_TIP[UnlitClose]", "Unlit trails close at sunset, lit trails at 22:00."],
  todayTipNewSnow: ["SkiResort.Hub.TODAY_TIP[NewSnow]", "Snowfall at the summit in the last 24 hours. One game day stands for a whole month. A powder day brings more skiers."],
  todayGroomed: ["SkiResort.Hub.TODAY[Groomed]", "Groomed last night"],
  /* after the close on a day with rides (hubRules.groomTonight): tonight's shift, counted from the close */
  todayGroomingTonight: ["SkiResort.Hub.TODAY[GroomingTonight]", "Grooming tonight"],
  todayTipGroomingTonight: ["SkiResort.Hub.TODAY_TIP[GroomingTonight]", "Trails groomed this evening and tonight, of the trails the groomers can groom."],
  todayTipGroomed: ["SkiResort.Hub.TODAY_TIP[Groomed]", "Trails groomed last night, of the trails the groomers can groom."],
  todayRides: ["SkiResort.Hub.TODAY[Rides]", "Lift rides"],
  todayTipRides: ["SkiResort.Hub.TODAY_TIP[Rides]", "Boardings on this ski area's lifts today."],
  todayLessons: ["SkiResort.Hub.TODAY[Lessons]", "Lessons booked"],
  todayTipLessons: ["SkiResort.Hub.TODAY_TIP[Lessons]", "Booked at the gate on arrival, before the first lift ride, so early in the day lessons can outnumber skiers."],
  todayVertical: ["SkiResort.Hub.TODAY[Vertical]", "Vertical skied"],
  todayTipVertical: ["SkiResort.Hub.TODAY_TIP[Vertical]", "The rise of every lift ride today, added up."],
  todayBusiest: ["SkiResort.Hub.TODAY[Busiest]", "Busiest lift"],
  /* the Lunches row, once a lunch was served today or yesterday. Its tip: the busiest lodge. */
  todayLunches: ["SkiResort.Hub.TODAY[Lunches]", "Lunches"],
  todayTipLunches: ["SkiResort.Hub.TODAY_TIP[Lunches]", "Skiers who stopped for lunch in a lodge near a lift station today. No lunch starts after early afternoon."],
  todayLine: ["SkiResort.Hub.TODAY[Line]", "Longest line"],
  todayEvents: ["SkiResort.Hub.TODAY[Events]", "Events"],
  todayNoEvents: ["SkiResort.Hub.TODAY[NoEvents]", "Nothing unusual today."],
  todayNoEventsYet: ["SkiResort.Hub.TODAY[NoEventsYet]", "No events yet today."],
  statusLimited: ["SkiResort.Hub.STATUS_WORD[Limited]", "Limited"],
  todayRunsUntil: ["SkiResort.Hub.TODAY[RunsUntil]", "Lifts open until"],
  convertMapRated: ["SkiResort.Hub.CONVERT_CARD[MapRated]", "On the map: each old run shows as the trails it becomes, in its rating color. Violet: a bowl. Red: cannot convert."],
  guestsGroupTramRides: ["SkiResort.Hub.GUESTS_GROUP[TramRides]", "Lift rides today"],
  tramRidesTip: ["SkiResort.Hub.SKIERS_TIP[TramRides]", "Rides on this area's lifts today. In summer the riders are sightseers: they ride up and back and do not ski."],
  todayEventSweepStartOne: ["SkiResort.Hub.TODAY_EVENT[SweepStartOne]", "Evening sweep under way: the open trail"],
  todayMoreEventOne: ["SkiResort.Hub.TODAY[MoreEventOne]", "1 more event today"],
  todayEventPowder: ["SkiResort.Hub.TODAY_EVENT[Powder]", "Powder day"],
  todayEventSeasonOpen: ["SkiResort.Hub.TODAY_EVENT[SeasonOpen]", "First day of the ski season"],
  todayEventRecord: ["SkiResort.Hub.TODAY_EVENT[Record]", "Busiest day on record"],
  todayEventLocalUp: ["SkiResort.Hub.TODAY_EVENT[LocalUp]", "A local skier reached the Advanced level"],
  todaySomeLift: ["SkiResort.Hub.TODAY[SomeLift]", "A lift"],
  todaySomeTrail: ["SkiResort.Hub.TODAY[SomeTrail]", "A trail"],
  todayTipLocalUp: ["SkiResort.Hub.TODAY_TIP[LocalUp]", "Grew up here and now skis black trails."],
  signFold: ["SkiResort.Hub.SIGN_FOLD", "Welcome Sign"],
  signTipFold: ["SkiResort.Hub.SIGN_TIP[Fold]", "The sign building alone, as its info panel shows it. Not a term of the sum: Efficiency above counts the whole ski area."],
  signRowEfficiency: ["SkiResort.Hub.SIGN_ROW[Efficiency]", "Efficiency"],
  signTipEfficiency: ["SkiResort.Hub.SIGN_TIP[Efficiency]", "The Welcome Sign alone, now. The score above also counts its lodges and averages a day."],
  signRowStaff: ["SkiResort.Hub.SIGN_ROW[Staff]", "Staff"],
  signTipJobs: ["SkiResort.Hub.SIGN_TIP[Jobs]", "The sign hosts the jobs of the lifts, Hut, Summit, patrol and off-road lodges."],
  signRowCost: ["SkiResort.Hub.SIGN_ROW[Cost]", "Upkeep and wages"],
  /* the staff card beside a selected lodge that carries jobs of its ski area, and the Buildings view's staff line */
  staffCardOwn: ["SkiResort.Hub.STAFF_CARD[Own]", "Lodge jobs"],
  staffCardArea: ["SkiResort.Hub.STAFF_CARD[Area]", "Ski area jobs"],
  /* the skier card beside a selected citizen on a ski day (SKIER_DOING_TEXT and SKIER_TICKET_TEXT hold its state and ticket words) */
  skierCardTitle: ["SkiResort.Hub.SKIER_CARD[Title]", "Skier"],
  skierCardRides: ["SkiResort.Hub.SKIER_CARD[Rides]", "Today"],
  skierCardRidesLoad: ["SkiResort.Hub.SKIER_CARD[RidesLoad]", "Since loading"],
  skierCardRidesOnlyOne: ["SkiResort.Hub.SKIER_CARD_FMT[RidesOnlyOne]", "1 ride"],
  skierCardTicket: ["SkiResort.Hub.SKIER_CARD[Ticket]", "Ticket"],
  skierCardLesson: ["SkiResort.Hub.SKIER_CARD[Lesson]", "Ski lesson"],
  skierCardFavorite: ["SkiResort.Hub.SKIER_CARD[Favorite]", "Favorite trail"],
  /* the legend of the avalanche areas beside the game's Disaster Control panel (the option's words) */
  avaLegendTitle: ["SkiResort.Hub.AVALANCHE_LEGEND[Title]", "Avalanche danger"],
  avaLegendAreas: ["SkiResort.Hub.AVALANCHE_LEGEND[Areas]", "Slopes where an avalanche can reach a building, a road or a track. It can destroy buildings of every kind, and people can die. Ski areas are not shown."],
  avaLegendLargest: ["SkiResort.Hub.AVALANCHE_LEGEND[Largest]", "The largest avalanche that can arrive there"],
  avaLegendSmall: ["SkiResort.Hub.AVALANCHE_LEGEND[Small]", "Small"],
  avaLegendLarge: ["SkiResort.Hub.AVALANCHE_LEGEND[Large]", "Large"],
  avaLegendVeryLarge: ["SkiResort.Hub.AVALANCHE_LEGEND[VeryLarge]", "Very large"],
  avaLegendComputing: ["SkiResort.Hub.AVALANCHE_LEGEND[Computing]", "The areas are still being computed."],
  signTipCost: ["SkiResort.Hub.SIGN_TIP[Cost]", "The Welcome Sign alone. Finances shows the whole ski area."],
  /* mountain hazards in the hub */
  mountainPatrol: ["SkiResort.Hub.MOUNTAIN[Patrol]", "Patrol coverage"],
  mountainTipPatrol: ["SkiResort.Hub.MOUNTAIN_TIP[Patrol]", "Share of trail area under patrol cover. A covered trail opens late after morning avalanche control. An uncovered one closes while danger is high."],
  mountainTipPatrolMax: ["SkiResort.Hub.MOUNTAIN_TIP[PatrolMax]", "Patrol covers every trail."],
  dangerLow: ["SkiResort.Hub.DANGER[Low]", "Low"],
  dangerModerate: ["SkiResort.Hub.DANGER[Moderate]", "Moderate"],
  dangerConsiderable: ["SkiResort.Hub.DANGER[Considerable]", "Considerable"],
  dangerHigh: ["SkiResort.Hub.DANGER[High]", "High"],
  dangerExtreme: ["SkiResort.Hub.DANGER[Extreme]", "Extreme"],
  todayDanger: ["SkiResort.Hub.TODAY[Danger]", "Avalanche danger"],
  todayTipDanger: ["SkiResort.Hub.TODAY_TIP[Danger]", "Highest danger on any trail, from fresh snow and warm spells on steep start zones."],
  todayEventControlOne: ["SkiResort.Hub.TODAY_EVENT[ControlOne]", "Avalanche control: 1 trail opens late"],
  todayEventBlastOne: ["SkiResort.Hub.TODAY_EVENT[BlastOne]", "The ski patrol blasted 1 trail"],
  todayEventCannonOne: ["SkiResort.Hub.TODAY_EVENT[CannonOne]", "An avalanche cannon cleared 1 trail"],
  runHazardControlNoTime: ["SkiResort.Hub.RUN_HAZARD[ControlNoTime]", "Closed for avalanche control."],
  runHazardDanger: ["SkiResort.Hub.RUN_HAZARD[Danger]", "Closed for avalanche danger. It reopens when the danger falls."],
  runHazardDebris: ["SkiResort.Hub.RUN_HAZARD[Debris]", "Buried by an avalanche. It reopens when the debris is cleared."],
  problemTipHazardClosed: ["SkiResort.Hub.PROBLEM_TIP[HazardClosed]", "No patrol covers these trails. They reopen when the danger falls."],
  problemTipHazardDebris: ["SkiResort.Hub.PROBLEM_TIP[HazardDebris]", "A slide closed these trails. They reopen when the debris is cleared."],
  liftWhyNoTrail: ["SkiResort.Hub.LIFT_WHY[NoTrail]", "no open trail at the top"],
  liftWhyDestroyed: ["SkiResort.Hub.LIFT_WHY[Destroyed]", "destroyed"],
  liftWhyDebris: ["SkiResort.Hub.LIFT_WHY[Debris]", "avalanche debris"],
  liftWhyOpening: ["SkiResort.Hub.LIFT_WHY[Opening]", "avalanche control"],
  liftWhyStorm: ["SkiResort.Hub.LIFT_WHY[Storm]", "storm"],
  /* line 2 of a closed lift row (hubRules.liftClosedLine), the words of LIFT_WHY */
  liftClosedControl: ["SkiResort.Hub.LIFT_CLOSED[ControlNoTime]", "Avalanche control"],
  liftClosedNoTrail: ["SkiResort.Hub.LIFT_CLOSED[NoTrail]", "No open trail at the top"],
  liftClosedPlayer: ["SkiResort.Hub.LIFT_CLOSED[Player]", "Closed by you"],
  liftClosedPower: ["SkiResort.Hub.LIFT_CLOSED[Power]", "No power at the base station"],
  liftClosedReopens: ["SkiResort.Hub.LIFT_CLOSED[Reopens]", "Opens within the hour"],
  /* the cut-off state line, the slide's roads, the injuries, the evening sweep */
  skiDaysCutOffNoRoad: ["SkiResort.Hub.SKI_DAYS[CutOffNoRoad]", "Cut off: avalanche debris on its road"],
  skiDaysTipCutOff: ["SkiResort.Hub.SKI_DAYS_TIP[CutOff]", "New day skiers cannot arrive until a road crew clears the debris, at most 24 hours. Skiers already here stay."],
  todaySomeRoad: ["SkiResort.Hub.TODAY[SomeRoad]", "a road"],
  todayTipAvalancheHurt: ["SkiResort.Hub.TODAY_TIP[AvalancheHurt]", "The patrol brings injured skiers to its building or the base station. There they wait for an ambulance."],
  todayTipRoadDebris: ["SkiResort.Hub.TODAY_TIP[RoadDebris]", "Avalanche debris. Cars drive at half speed there. A road crew clears it, or the resort's crew after 24 hours."],
  todayTipPatrolSweep: ["SkiResort.Hub.TODAY_TIP[PatrolSweep]", "After the last skier, the patrol skis the open trails. Staff on duty go first, then staff called in from home."],
  todayEventSweepOne: ["SkiResort.Hub.TODAY_EVENT[SweepOne]", "Evening sweep: the open trail swept"],
  todayEventSweepNone: ["SkiResort.Hub.TODAY_EVENT[SweepNone]", "Evening sweep: the open trail not swept"],
} as const;

/* Placeholder entries: only as <LocText entry={HUB_FMT.x} args={...} /> (gate R5, R13). */
export const HUB_FMT = {
  mountainCatTracks: ["SkiResort.Hub.MOUNTAIN_FMT[CatTracks]", "Cat tracks: {N}"],
  // folded per-lift band rows (hubRules.foldBandRows), the Lifts tile's power line, the list pager
  problemGroupLiftUnfinished: ["SkiResort.Hub.PROBLEM_GROUP[LiftUnfinished]", "Unfinished: {NAMES}"],
  problemGroupLiftNoPower: ["SkiResort.Hub.PROBLEM_GROUP[LiftNoPower]", "No power: {NAMES}"],
  problemGroupLiftSectionMissing: ["SkiResort.Hub.PROBLEM_GROUP[LiftSectionMissing]", "Section missing: {NAMES}"],
  tileTipPowered: ["SkiResort.Hub.TILE_TIP_POWERED", "Running with power: {N}"],
  // the Trails and Lifts tiles' closed count (a hazard, a storm hold, the player's Close)
  tileTipClosed: ["SkiResort.Hub.TILE_TIP_CLOSED", "Closed now: {N}"],
  tileTipOpen: ["SkiResort.Hub.TILE_TIP_OPEN", "Open now: {N}"],
  /* the Trails tile while the area takes no skier (hubRules.areaShut): the trails with snow to open */
  tileTipReady: ["SkiResort.Hub.TILE_TIP_READY", "Snow to open: {N}"],
  /* The Lifts tile's count of complete lifts that carry nobody now (closed, no power, chairs stopped) */
  tileTipLiftsOff: ["SkiResort.Hub.TILE_TIP_LIFTS_OFF", "Not running now: {N}"],
  tileTipLiftsNoRiders: ["SkiResort.Hub.TILE_TIP_LIFTS_NO_RIDERS", "Open without riders: {N}"],
  /* the Finances tile shows the short form (1.2M) from 1,000,000: {AMOUNT} = the exact signed Net */
  tileTipMoneyExact: ["SkiResort.Hub.TILE_TIP_MONEY_EXACT", "Exact amount: {AMOUNT}"],
  pagePosition: ["SkiResort.Hub.PAGE_POSITION", "{N} / {COUNT}"],
  // a selector item's counts (hubRules.resortCountsVariant picks, and "one" is HUB_LOC.resortCountsOne)
  resortCounts: ["SkiResort.Hub.RESORT_COUNTS[Many]", "{RUNS} trails · {LODGES} lodges"],
  resortCountsRunOne: ["SkiResort.Hub.RESORT_COUNTS[RunOne]", "1 trail · {LODGES} lodges"],
  resortCountsLodgeOne: ["SkiResort.Hub.RESORT_COUNTS[LodgeOne]", "{RUNS} trails · 1 lodge"],
  contractMismatchCore: ["SkiResort.Hub.CONTRACT_MISMATCH_CORE", "This panel (version {UI}) and the mod's DLL (version {DLL}) come from different builds. Building still works. The resort statistics stay hidden until the mod is reinstalled."],
  /* the warning of the building card and the status line of the tile "Use as lodge" while no ski area has a run or a lift station ({M} = SlopesideMaxM) */
  mergeWarnNoGeometry: ["SkiResort.Hub.MERGE_WARN[NoGeometry]", "A lodge needs a trail or a lift within {M}."],
  /* the building card's lines with a number (CARD_FACT) */
  cardHotelWalk: ["SkiResort.Hub.CARD_LINE[HotelWalk]", "Its guests walk {M} to a lodge."],
  cardLodgeSize: ["SkiResort.Hub.CARD_LINE[LodgeSize]", "{TIER} for {N} skiers a day."],
  cardAttractionThen: ["SkiResort.Hub.CARD_LINE[AttractionThen]", "Attraction: {A}, then {B}."],
  cardOncePrice: ["SkiResort.Hub.CARD_LINE[OncePrice]", "{COST} once."],
  cardCannonGas: ["SkiResort.Hub.CARD_LINE[CannonGas]", "{COST} a trail, each morning it fires."],
  cardCannonNoZone: ["SkiResort.Hub.CARD_LINE[CannonNoZone]", "Build it within {M} of a start zone."],
  /* the line under a cannon's row in the Buildings view */
  cannonNoZone: ["SkiResort.Hub.CANNON[NoZone]", "No start zone within {M}."],
  cardMonthlyFee: ["SkiResort.Hub.CARD_LINE[MonthlyFee]", "{COST}, not in the city budget."],
  cardRestart: ["SkiResort.Hub.CARD_LINE[Restart]", "Again: {COST}, {TIER}."],
  hotelsRooms: ["SkiResort.Hub.HOTELS[Rooms]", "{N} of {TOTAL} rooms taken"],
  hotelsTip: ["SkiResort.Hub.HOTELS[Tip]", "Hotels within a {M} walk of a road lodge."],
  /* Sync Resort. {N} = objects of the area Sync can bring up to date (Button) or checked rows (Run) */
  syncButton: ["SkiResort.Hub.SYNC_FMT[Button]", "Sync resort ({N})"],
  syncRun: ["SkiResort.Hub.SYNC_FMT[Run]", "Sync {N}"],
  syncProgress: ["SkiResort.Hub.SYNC_FMT[Progress]", "Synced {DONE} of {TOTAL}"],
  syncFailed: ["SkiResort.Hub.SYNC_FMT[Failed]", "Not synced: {N}"],
  statusLine: ["SkiResort.Hub.STATUS_LINE", "{STATE}"],
  statusLineOne: ["SkiResort.Hub.STATUS_LINE_ONE", "{STATE}"],
  statusLineEst: ["SkiResort.Hub.STATUS_LINE_EST", "{STATE} ≈"],
  statusLineOneEst: ["SkiResort.Hub.STATUS_LINE_ONE_EST", "{STATE} ≈"],
  statusLinePartly: ["SkiResort.Hub.STATUS_LINE_PARTLY", "{STATE} · {PARTLY} patchy"],
  statusLinePartlyOne: ["SkiResort.Hub.STATUS_LINE_PARTLY_ONE", "{STATE} · {PARTLY} patchy"],
  statusLinePartlyEst: ["SkiResort.Hub.STATUS_LINE_PARTLY_EST", "{STATE} · ≈ {PARTLY} patchy"],
  statusLinePartlyOneEst: ["SkiResort.Hub.STATUS_LINE_PARTLY_ONE_EST", "{STATE} · ≈ {PARTLY} patchy"],
  statusTipCounts: ["SkiResort.Hub.STATUS_TIP_COUNTS", "Open {OPEN} · patchy {PARTLY} · closed {CLOSED}"],
  statusTipTemp: ["SkiResort.Hub.STATUS_TIP_TEMP", "Day average at the top of the highest trail: {TEMP}"],
  /* the status tooltip line while powder > 0 ({PCT} = skiDaysPowderPct) */
  statusTipPowder: ["SkiResort.Hub.STATUS_TIP_POWDER", "Fresh snow at the top: powder {PCT}. More skiers come."],
  statusSnow: ["SkiResort.Hub.STATUS_SNOW", "{DEPTH} cm · {PCT} covered"],
  statusSnowIn: ["SkiResort.Hub.STATUS_SNOW_IN", "{DEPTH} in · {PCT} covered"], // US customary units
  /* a lift station's one dock fact line, ONE text node (Gameface stacked the number and two text nodes on 3 lines) */
  dockStationFacts: ["SkiResort.Hub.DOCK_STATION_FACTS", "{POWER} · {TERRAIN}"],
  problemLodgesSomeOff: ["SkiResort.Hub.PROBLEM[LodgesSomeOff]", "Lodges deactivated: {N}"],
  /* the Overview line for the lodges the resort closed for the off-season (a fact, no problem) */
  lodgesOffSeason: ["SkiResort.Hub.LODGES_OFF_SEASON", "Lodges closed for the off-season: {N}"],
  /* the same in a winter with no open trail and while the old runs wait (hubRules.closedWhy) */
  lodgesOffSeasonNoTrail: ["SkiResort.Hub.LODGES_OFF_SEASON[NoTrail]", "Lodges closed while no trail is open: {N}"],
  lodgesOffSeasonConvert: ["SkiResort.Hub.CONVERT_LINE[LodgesClosed]", "Lodges closed until the old runs are converted: {N}"],
  problemEfficiency: ["SkiResort.Hub.PROBLEM[Efficiency]", "Efficiency {PCT}: {REASON}"],
  problemEfficiencyBare: ["SkiResort.Hub.PROBLEM[EfficiencyBare]", "Efficiency {PCT}"],
  problemNotRunning: ["SkiResort.Hub.PROBLEM[NotRunning]", "Welcome Sign stopped: {REASON}"],
  problemNotRunningBare: ["SkiResort.Hub.PROBLEM[NotRunningBare]", "Welcome Sign stopped"],
  problemLiftNoPower: ["SkiResort.Hub.PROBLEM[LiftNoPower]", "{NAME}: no power"],
  problemLiftSectionMissing: ["SkiResort.Hub.PROBLEM[LiftSectionMissing]", "{NAME}: section missing"],
  problemLiftUnfinished: ["SkiResort.Hub.PROBLEM[LiftUnfinished]", "{NAME}: unfinished"],
  problemSkiDaysNoGuestsNear: ["SkiResort.Hub.PROBLEM[SkiDaysNoGuestsNear]", "Nearest guests: {KM}"],
  problemStationsPair: ["SkiResort.Hub.PROBLEM[StationsPair]", "{NAME}: no lift line yet"],
  problemStationsBaseOnly: ["SkiResort.Hub.PROBLEM[StationsBaseOnly]", "{NAME}: no top station yet"],
  problemStationsTopOnly: ["SkiResort.Hub.PROBLEM[StationsTopOnly]", "{NAME}: no base station yet"],
  problemLiftChairsStopped: ["SkiResort.Hub.PROBLEM[LiftChairsStopped]", "{NAME}: chairs stopped"],
  /* C# HubProblemCode LiftNoRiders (detail = LIFT_FEED): the lift runs but no skier can reach its base */
  problemLiftNoRidersWay: ["SkiResort.Hub.PROBLEM[LiftNoRidersWay]", "{NAME}: no skiers reach it"],
  problemLiftNoRidersUnfed: ["SkiResort.Hub.PROBLEM[LiftNoRidersUnfed]", "{NAME}: reached only from lifts without riders"],
  /* C# HubProblemCode LiftLongLine: {N} = detail, the people in line */
  problemLiftLongLine: ["SkiResort.Hub.PROBLEM[LiftLongLine]", "{NAME}: {N} in line"],
  problemLiftOut: ["SkiResort.Hub.PROBLEM[LiftOut]", "{NAME}: no guests until you load the city again"],
  joinWhyTooSteep: ["SkiResort.CatTrack.TOO_STEEP", "Too steep: the track needs about {SHORT} more length. Add a switchback."],
  trailJoinEndTop: ["SkiResort.Hub.TRAIL_JOIN_END[Top]", "Top ends short of {NAME}."],
  trailJoinEndBottom: ["SkiResort.Hub.TRAIL_JOIN_END[Bottom]", "Bottom ends short of {NAME}."],
  problemMixedLiftTypes: ["SkiResort.Hub.PROBLEM[MixedLiftTypes]", "{NAME} mixes lift types"],
  /* {DEG} = the bend in tenths shown with one decimal (detail / 10), {N} = the tower number (count) */
  problemLiftBend: ["SkiResort.Hub.PROBLEM[LiftBend]", "{NAME}: rope turns {DEG} at tower {N}"],
  /* {N} = the number of the tower whose rope goes furthest past what its sheave train follows (count) */
  problemLiftTrainLimit: ["SkiResort.Hub.PROBLEM[LiftTrainLimit]", "{NAME}: tower {N}'s wheels cannot follow the rope"],
  /* {CARRIERS} = CARRIERS[Chairs], [Cabins] or [Bars], {M} = their height above the ground in tenths shown with one decimal (detail / 10). The
     tip names the span (a 1080 band row fits about 49 characters) */
  problemLiftLowSpan: ["SkiResort.Hub.PROBLEM[LiftLowSpan]", "{NAME}: {CARRIERS} pass {M} above the ground"],
  /* the same at or below the ground (detail 0) */
  problemLiftLowSpanGround: ["SkiResort.Hub.PROBLEM[LiftLowSpanGround]", "{NAME}: {CARRIERS} touch the ground"],
  /* C# HubProblemCode LiftLowSpan (LiftClearanceSystem: the planner's floor, LiftTowerPlanConstants FloorM). Shown only. The lift is
     unchanged. {WHERE} = LOW_SPAN[Towers], [Station] or [Stations] */
  problemTipLiftLowSpan: ["SkiResort.Hub.PROBLEM_TIP[LiftLowSpan]", "{WHERE}. To raise it, redraw that section: the lift tool keeps chairs and cabins {CHAIR} clear, tram cabins {TRAM}."],
  /* the same on a T-bar */
  problemTipLiftLowSpanTBar: ["SkiResort.Hub.PROBLEM_TIP[LiftLowSpanTBar]", "{WHERE}. To raise it, redraw that section: the lift tool keeps the empty bars off the snow."],
  /* {A}, {B} = the tower numbers at the span's ends (count, more) */
  lowSpanTowers: ["SkiResort.Hub.LOW_SPAN[Towers]", "Between towers {A} and {B}"],
  /* {N} = the span's one tower (count or more: the other end is a station) */
  lowSpanStation: ["SkiResort.Hub.LOW_SPAN[Station]", "Between tower {N} and the station"],
  /* the parking row when its lodge is one of the area's car space rows (lodgeParking$, hubRules.parkingLodgeOf). {NAME} = the
     player's name for it, else its LODGE_BUILDING word or LODGE_BUILDING_NUMBERED. {N} = the other lodges without parking */
  problemNoParkingAt: ["SkiResort.Hub.PROBLEM[NoParkingAt]", "No parking: {NAME}"],
  /* the road row, named the same way (its building from the buildings$ rows, a ski school too) */
  problemLodgeNoRoadAt: ["SkiResort.Hub.PROBLEM[LodgeNoRoadAt]", "Not connected: {NAME}"],
  problemLodgeNoRoadAtMore: ["SkiResort.Hub.PROBLEM[LodgeNoRoadAtMore]", "Not connected: {NAME} and {N} more"],
  /* the road row of a lodge whose cat track stops short (C# detail = the gap in meters, subjectTop = what it stops short of).
     {GAP} = the meters the track lacks to link, {HOST} = the road lodge or depot */
  problemLodgeTrackShort: ["SkiResort.Hub.PROBLEM[LodgeTrackShort]", "{NAME}: cat track stops short"],
  problemTipLodgeTrackShortHost: ["SkiResort.Hub.PROBLEM_TIP[LodgeTrackShortHost]", "Its cat track is {GAP} too short to reach {HOST}."],
  problemTipLodgeTrackShort: ["SkiResort.Hub.PROBLEM_TIP[LodgeTrackShort]", "A linked cat track is {GAP} too far away."],
  problemNoParkingAtMore: ["SkiResort.Hub.PROBLEM[NoParkingAtMore]", "No parking: {NAME} and {N} more"],
  problemSummitLodgeNotLiftServed: ["SkiResort.Hub.PROBLEM[SummitLodgeNotLiftServed]", "Summit lodges unreached: {N}"],
  problemRunsUnserved: ["SkiResort.Hub.PROBLEM[RunsUnserved]", "Trails without a lift: {N}"],
  problemRunsUnrateable: ["SkiResort.Hub.PROBLEM[RunsUnrateable]", "Trails that cannot be rated: {N}"],
  problemRunsRating: ["SkiResort.Hub.PROBLEM[RunsRating]", "Trails being rated: {N}"],
  problemRunsFlat: ["SkiResort.Hub.PROBLEM[RunsFlat]", "Trails too flat to score: {N}"],
  problemTrailLooseEnd: ["SkiResort.Hub.PROBLEM[TrailLooseEnd]", "{N} trail ends stop short of another trail"],
  problemFreeLodges: ["SkiResort.Hub.PROBLEM[FreeLodges]", "Lodges in no ski area: {N}"],
  problemSchoolsNotLinked: ["SkiResort.Hub.PROBLEM[SchoolsNotLinked]", "Ski schools in no ski area: {N}"],
  problemMore: ["SkiResort.Hub.PROBLEM_MORE", "{N} more problems"],
  problemMoreOne: ["SkiResort.Hub.PROBLEM_MORE_ONE", "1 more problem"],
  problemTipNoLift: ["SkiResort.Hub.PROBLEM_TIP[NoLift]", "A trail scores {PCT} until a running lift reaches its top: within {DIST} of the line, at most {RISE} above the top station."],
  problemTipRunsUnserved: ["SkiResort.Hub.PROBLEM_TIP[RunsUnserved]", "Each scores {PCT} until a running lift reaches its top: within {DIST} of the line, at most {RISE} above the top station."],
  problemGainEfficiency: ["SkiResort.Hub.PROBLEM_GAIN[Efficiency]", "To raise the attraction to {FULL}, raise efficiency to 100%."],
  problemGainLodge: ["SkiResort.Hub.PROBLEM_GAIN[Lodge]", "To raise the attraction to {A}, build a lodge."],
  problemGainLodgesOn: ["SkiResort.Hub.PROBLEM_GAIN[LodgesOn]", "To raise the attraction to {A}, activate them."],
  problemGainSummitServed: ["SkiResort.Hub.PROBLEM_GAIN[SummitServed]", "To raise the attraction to {A}, reach them all."],
  problemGainLiftPower: ["SkiResort.Hub.PROBLEM_GAIN[LiftPower]", "To raise the attraction to {A}, power its base station."],
  problemGainLiftsPower: ["SkiResort.Hub.PROBLEM_GAIN[LiftsPower]", "To raise the attraction to {A}, power their base stations."],
  // the Overview tourism group.
  bonusValue: ["SkiResort.Hub.BONUS_VALUE", "+{PCT} (of {CAP})"],
  bonusTipArea: ["SkiResort.Hub.BONUS_TIP_AREA", "This ski area adds {PCT}:"],
  bonusTipLifts: ["SkiResort.Hub.BONUS_TIP_LIFTS", "Running lift lines: {N}"],
  bonusTipLodges: ["SkiResort.Hub.BONUS_TIP_LODGES", "Lodge points: {N} (hut 1 to grand 3, a city building 2)"],
  bonusTipStars: ["SkiResort.Hub.BONUS_TIP_STARS", "Resort stars: {N}"],
  bonusTipCapped: ["SkiResort.Hub.BONUS_TIP_CAPPED", "Lifts and lodges are at their maximum: {CAP}, the Options limit. All ski areas together reach {SUM}."],
  hotelTip: ["SkiResort.Hub.HOTEL_TIP", "Hotels within a {M} walk of a lodge: {RENTED} of {ROOMS} rooms taken, one per tourist group. They are not in the lodge guest counts."],
  spendMonth: ["SkiResort.Hub.SPEND_MONTH", "{MONEY} a month"],
  staffLine: ["SkiResort.Hub.STAFF_LINE", "Staff: {FILLED} of {JOBS}"],
  tileTipFull: ["SkiResort.Hub.TILE_TIP_FULL", "At full efficiency: {N}"],
  tileTipStaffing: ["SkiResort.Hub.TILE_TIP_STAFFING", "Efficiency now: {PCT}"],
  tileTipPartly: ["SkiResort.Hub.TILE_TIP_PARTLY", "Patchy: {N}"],
  tileTipUnfinished: ["SkiResort.Hub.TILE_TIP_UNFINISHED", "Not complete yet: {N}"],
  tileTipLast: ["SkiResort.Hub.TILE_TIP_LAST", "{MONTH}: {N}"],
  // {MONTH} = the month's name (monthName(city.month))
  tileTipGuests: ["SkiResort.Hub.TILE_TIP[Guests]", "{MONTH}: tourists who arrived at the lodges or the Welcome Sign, and residents who visited a lodge."],
  scoreBarTip: ["SkiResort.Hub.SCORE_BAR_TIP", "{NOW} now, {FULL} at full efficiency, out of 300. A park is about 10, a tourist attraction 50, a landmark 120."],
  receiptTipLodges: ["SkiResort.Hub.RECEIPT_TIP_LODGES", "Active lodges: {N}"],
  receiptParts: ["SkiResort.Hub.RECEIPT_PARTS", "(trails {RUNS} + lifts {LIFTS}) × variety {VARIETY} × vertical {VERTICAL}"],
  /* RECEIPT_PARTS with the school term, while ResortLive.schoolValue > 0 (hubRules.receiptPartsVariant) */
  receiptPartsSchool: ["SkiResort.Hub.RECEIPT_PARTS_SCHOOL", "(trails {RUNS} + lifts {LIFTS} + school {SCHOOL}) × variety {VARIETY} × vertical {VERTICAL}"],
  /* RECEIPT_PARTS with the terrain park term (ResortLive.parkValue > 0), with and without the school */
  receiptPartsParks: ["SkiResort.Hub.RECEIPT_PARTS_PARKS", "(trails {RUNS} + lifts {LIFTS} + terrain parks {PARKS}) × variety {VARIETY} × vertical {VERTICAL}"],
  receiptPartsSchoolParks: ["SkiResort.Hub.RECEIPT_PARTS_SCHOOL_PARKS", "(trails {RUNS} + lifts {LIFTS} + school {SCHOOL} + terrain parks {PARKS}) × variety {VARIETY} × vertical {VERTICAL}"],
  /*
   * the second line under Runs and lifts. The row's value is {K} x the square root of the parts line (HubRules.Terrain = K x
   * sqrt(S), S = (runs + lifts + school) x variety x vertical, see SkiResortScore). {TERRAIN} = ResortLive.terrain. The UI
   * multiplies nothing.
   */
  receiptRoot: ["SkiResort.Hub.RECEIPT_ROOT", "{K} × the square root of the line above = {TERRAIN}"],
  /* the lodge-base tooltip's best tier ({NAME} = its LODGE_TIER word: an own lodge or a merged building) and the others' extras ({E}) */
  receiptTipLodgeBest: ["SkiResort.Hub.RECEIPT_TIP_LODGE_BEST", "Best tier: {NAME}."],
  receiptTipVertical: ["SkiResort.Hub.RECEIPT_TIP[Vertical]", "+1% per {STEP} between the lowest and highest <icon:openpatchy> trail, up to double at {TOP}. Now: {M}."],
  /* the missing lines' parts with a number */
  runsMissingClosed: ["SkiResort.Hub.RECEIPT_MISSING[Runs.Closed]", "{N} <icon:closed>"],
  runsMissingPatchy: ["SkiResort.Hub.RECEIPT_MISSING[Runs.Patchy]", "{N} <icon:patchy>"],
  runsMissingNoLift: ["SkiResort.Hub.RECEIPT_MISSING[Runs.NoLift]", "{N} no <icon:lift>"],
  liftsMissingNoPower: ["SkiResort.Hub.RECEIPT_MISSING[Lifts.NoPower]", "{N} without <icon:power>"],
  liftsMissingUnfinished: ["SkiResort.Hub.RECEIPT_MISSING[Lifts.Unfinished]", "{N} unfinished"],
  liftsClosedForDay: ["SkiResort.Hub.RECEIPT_TIP[LiftsClosed]", "{N} you kept closed: no points."],
  liftsMissingSeason: ["SkiResort.Hub.RECEIPT_MISSING[Lifts.Season]", "{N} off-season"],
  receiptMissingVertical: ["SkiResort.Hub.RECEIPT_MISSING[Vertical]", "To the full bonus: {M}"],
  receiptMissingLodges: ["SkiResort.Hub.RECEIPT_MISSING[LodgeBase]", "Other lodges: {E} of 24"],
  receiptOpen: ["SkiResort.Hub.RECEIPT_OPEN", "Open now: {PCT}"],
  receiptTipOpen: ["SkiResort.Hub.RECEIPT_TIP[Open]", "Closed trails add nothing and patchy trails add part of their value. With every trail fully open, trails would add {FULL}."],
  diffTipPending: ["SkiResort.Hub.DIFF_TIP_PENDING", "Being rated: {N}"],
  diffTipUnrateable: ["SkiResort.Hub.DIFF_TIP_UNRATEABLE", "Cannot be rated: {N}"],
  areaHa: ["SkiResort.Hub.AREA_HA", "{HA} ha"],
  /** Options > Lengths and elevation is imperial (parts.tsx areaArg / speedArg). */
  areaAcres: ["SkiResort.Hub.AREA_ACRES", "{HA} acres"],
  areaAcre: ["SkiResort.Hub.AREA_ACRE", "{HA} acre"],
  speedMps: ["SkiResort.Hub.SPEED_MPS", "{N} m/s"],
  speedFpm: ["SkiResort.Hub.SPEED_FPM", "{N} ft/min"],
  snowDepth: ["SkiResort.Hub.SNOW_DEPTH", "{DEPTH} cm"],
  // the depth under vanilla's US customary units (Options > Weather, parts.tsx useUnits().depthImperial / depthValue: whole inches)
  snowDepthIn: ["SkiResort.Hub.SNOW_DEPTH_IN", "{DEPTH} in"],
  /* the snow report. {ELEV} = an elevation (Unit.Height), {DEPTH} / {SUMMIT} / {BASE} = SNOW_DEPTH or SNOW_DEPTH_IN, {TEMP} = Unit.Temperature, {MONTH} = the ski season's first month */
  snowReportSummit: ["SkiResort.Hub.SNOW_REPORT_SUMMIT", "Summit, {ELEV}"],
  snowReportBase: ["SkiResort.Hub.SNOW_REPORT_BASE", "Base, {ELEV}"],
  snowReportAt: ["SkiResort.Hub.SNOW_REPORT_AT", "{DEPTH} of snow, {TEMP}"],
  snowReportAtNoDepth: ["SkiResort.Hub.SNOW_REPORT_AT_NO_DEPTH", "{TEMP}"],
  snowReportPair: ["SkiResort.Hub.SNOW_REPORT_PAIR", "{SUMMIT} summit, {BASE} base"],
  snowReportSince: ["SkiResort.Hub.SNOW_REPORT_SINCE", "Season snowfall counts from {MONTH} 1, the start of the ski season."],
  runOpenOpen: ["SkiResort.Hub.RUN_OPEN[Open]", "Open · {PCT}"],
  // the same snow line on a trail a hazard keeps shut (it is not open)
  runOpenSnow: ["SkiResort.Hub.RUN_OPEN[Snow]", "Snow: {PCT} of it has at least {KEEP} of snow"],
  runOpenPartly: ["SkiResort.Hub.RUN_OPEN[Partly]", "Patchy: {PCT} of it has enough snow to ski"],
  runOpenClosed: ["SkiResort.Hub.RUN_OPEN[Closed]", "Closed: {PCT} of it has {OPEN} of snow. It opens at 60%"],
  runOpenClosedCheck: ["SkiResort.Hub.RUN_OPEN[ClosedCheck]", "Closed: {PCT} of it has {OPEN} of snow. It opens in the morning"],
  runOpenClosedGap: ["SkiResort.Hub.RUN_OPEN[ClosedGap]", "Closed: {PCT} of it has {OPEN} of snow"],
  runNotServed: ["SkiResort.Hub.RUN_NOT_SERVED", "No lift to its top: counts {PCT}"],
  liftDetail: ["SkiResort.Hub.LIFT_DETAIL", "{CAP} skiers/h · {N} trails"],
  liftDetailOne: ["SkiResort.Hub.LIFT_DETAIL_ONE", "{CAP} skiers/h · 1 trail"],
  liftDetailNone: ["SkiResort.Hub.LIFT_DETAIL_NONE", "{CAP} skiers/h · no trails"],
  liftRideMin: ["SkiResort.Hub.LIFT_RIDE_MIN", "{MIN} min"],
  // LiftRow.seats / speedMps per lift type. Both texts hold for the tram too
  liftRideTip: ["SkiResort.Hub.LIFT_RIDE_TIP", "Base to top at {SPEED} line speed, at 1× game speed."],
  // an unpowered lift counts none
  liftCapacityTip: ["SkiResort.Hub.LIFT_CAPACITY_TIP", "{SEATS} seats per chair or cabin at {SPEED}. Tram: time at stops included. None without power or an open trail."],
  capacityValue: ["SkiResort.Hub.CAPACITY_VALUE", "{CAP} skiers/h"],
  /* a summer total of trams only: riders, not skiers (the tram row says riders/h too) */
  capacityValueRiders: ["SkiResort.Hub.CAPACITY_VALUE[Riders]", "{CAP} riders/h"],
  /* a running lift's live wait beside its clock, from 5 min up (LiftRiderRules.RowWaitOnS) */
  liftLineRow: ["SkiResort.Hub.LIFT_LINE_ROW", "{N} in line"],
  /* {N} = LiftRiderCount.held, shown only when it is above 0. 1 hour = SkiCustodyRules.HoldWindowFrames (a game hour). */
  liftRidersHeldTip: ["SkiResort.Hub.LIFT_RIDERS_TIP[Held]", "{N} of them lost their chair when a lift section was rebuilt or removed. They board first and leave after 1 hour without a chair."],
  /* {N} = LiftRiderCount.shared, shown only when 2 or more lifts load at the base station */
  liftCloseTipShared: ["SkiResort.Hub.LIFT_CLOSE_TIP[Shared]", "{N} lifts load at this base station. The choice applies to all of them."],
  /* {N} = LiftRidersState.more: the open lift's riders beyond the listed names */
  liftRidersMore: ["SkiResort.Hub.LIFT_RIDERS_MORE", "{N} more riders"],
  // The Guests view names a month bare, "{MONTH}" (bars, column heads and their tooltips). {MONTH} = monthName(city.month), last month's = city.month - 1.
  guestsMonthThis: ["SkiResort.Hub.GUESTS_MONTH[This]", "{MONTH}"],
  /* a seat row's and the fold header's value ({N} people inside, "–" while unknown, of {SEATS}) and the row tooltip's lines.
     {PCT} = hubRules.seatPercent. {SKIERS} / {OTHERS} = the lunch skiers and the other visitors. {TIME} = the clock in the game's time format.
     {N} on the Fullest and PerMonth lines is a count of people and of arrivals. */
  seatsOf: ["SkiResort.Hub.SEATS_FMT[Of]", "{N} of {SEATS}"],
  seatsFull: ["SkiResort.Hub.SEATS_FMT[Full]", "{PCT} of the seats are taken."],
  seatsSplit: ["SkiResort.Hub.SEATS_FMT[Split]", "Skiers at lunch: {SKIERS}. Other visitors: {OTHERS}."],
  seatsFullest: ["SkiResort.Hub.SEATS_FMT[Fullest]", "Fullest today: {N} at {TIME}."],
  seatsPerMonth: ["SkiResort.Hub.SEATS_FMT[PerMonth]", "Visitors per month: {N}. The game counts each arrival, skiers too."],
  /* {N} = LodgeSeatRow.lunches (lunches started today). {DIST} = the link reach (hubRules.LUNCH_LINK_M, C# SkiLunchRules.LinkM) as a length */
  seatsLunches: ["SkiResort.Hub.SEATS_FMT[Lunches]", "Lunches today: {N}."],
  seatsNoLink: ["SkiResort.Hub.SEATS_FMT[NoLink]", "No lift station is within {DIST}, so no skier comes here for lunch."],
  seatsLunchLever: ["SkiResort.Hub.SEATS_FMT[LunchLever]", "To bring skiers here for lunch, build a lift station within {DIST}."],
  /* {NAME} = a LODGE_BUILDING word, {N} = the lodge's number in its area (LodgeParkingRow.number > 0: two or more of that building there) */
  lodgeBuildingNumbered: ["SkiResort.Hub.LODGE_BUILDING_NUMBERED", "{NAME} {N}"],
  guestsMonthLast: ["SkiResort.Hub.GUESTS_MONTH[Last]", "{MONTH}"],
  guestsTipPaid: ["SkiResort.Hub.GUESTS_TIP[Paid]", "{MONTH}: {GUESTS} guests, {PAID} paid, {HOLDERS} on a pass, {UNPAID} could not pay, {FREE} free while tickets were off or closed."],
  ticketsNoteOpen: ["SkiResort.Hub.TICKETS_NOTE[Open]", "Each guest without a pass pays {PRICE} on arrival. To change it, use the ticket slider in the Finances view."],
  /* both guest bars' tooltip, {MAX} = hubRules.guestBarScale */
  guestsBarScale: ["SkiResort.Hub.GUESTS_BAR_SCALE", "Full bar: {MAX} guests"],
  /* {N} = skiDaysCap, the capacity at once */
  skiDaysRoomRuns: ["SkiResort.Hub.SKI_DAYS[RoomRuns]", "Trails limit it to {N}"],
  skiDaysRoomLodges: ["SkiResort.Hub.SKI_DAYS[RoomLodges]", "Lodges limit it to {N}"],
  skiDaysRoomParking: ["SkiResort.Hub.SKI_DAYS[RoomParking]", "Parking: {N} more by car"],
  skiDaysRoomLifts: ["SkiResort.Hub.SKI_DAYS[RoomLifts]", "Lifts limit it to {N}"],
  skiDaysRoom: ["SkiResort.Hub.SKI_DAYS[Room]", "Room for {N}"],
  /* The Ski days row's tooltip: the three classes partition {SENT} ("close by" = the walk class). */
  skiDaysTipSent: ["SkiResort.Hub.SKI_DAYS_TIP[Sent]", "{MONTH}: {SENT} sent, {ARRIVED} reached a lodge"],
  /* the split of the sent skiers ("close by" = the walk class, sent - car - no car) */
  skiDaysTipSplit: ["SkiResort.Hub.SKI_DAYS_TIP[Split]", "Close by {WALK} · by car {CAR} · far, no car {FAR}"],
  skiDaysTipNow: ["SkiResort.Hub.SKI_DAYS_TIP[Now]", "On the hill or on the way now: {NOW} of {CAP}"],
  /* {NAME} = CityStats.tripPlanner, the known mod's name (hubRules.tripPlannerNote "known" / "knownOff") */
  tripPlannerNote: ["SkiResort.Hub.TRIP_PLANNER_NOTE[Known]", "Detected: {NAME}. It replaces the game's trip planner, so trip times can differ."],
  tripPlannerNoteOff: ["SkiResort.Hub.TRIP_PLANNER_NOTE[KnownOff]", "Ski days off: {NAME} replaced the game's leisure systems."],
  /* the values in the headings of the Prices and Season pass folds */
  foldTicket: ["SkiResort.Hub.FOLD_VALUE[Ticket]", "Ticket {PRICE}"],
  foldPasses: ["SkiResort.Hub.FOLD_VALUE[Passes]", "{N} sold"],
  foldPassesOf: ["SkiResort.Hub.FOLD_VALUE[PassesOf]", "{N} of {MAX} sold"],
  moneyTicketsLast: ["SkiResort.Hub.MONEY_TICKETS[Last]", "Lift tickets, {MONTH}: {N} paid"],
  moneyColMonth: ["SkiResort.Hub.MONEY_COL_MONTH", "{MONTH} so far"],
  moneyTipPassesMonth: ["SkiResort.Hub.MONEY_TIP[PassesMonth]", "Season passes sold this month and the day fees of destination passes."],
  moneyTipLiftsRate: ["SkiResort.Hub.MONEY_TIP[LiftsRate]", "Booked this month so far. At today's rate: {RATE} per month."],
  moneyTipSoFar: ["SkiResort.Hub.MONEY_TIP[SoFar]", "{RATE} per month at today's staff and budget. {SHARE} of the month so far. An estimate: it moves with staff and lodges."],
  moneyRowPasses: ["SkiResort.Hub.MONEY_ROW[Passes]", "Season passes sold · {N}"],
  moneyRowPassHolders: ["SkiResort.Hub.MONEY_ROW[PassHolders]", "Pass holder visits, {MONTH}"],
  /* {N} = the pre-season sale's passes (Integer) / the lessons taken this month (Integer) */
  moneyRowPassesPre: ["SkiResort.Hub.MONEY_ROW[PassesPre]", "Passes bought from home · {N}"],
  moneyRowLessons: ["SkiResort.Hub.MONEY_ROW[Lessons]", "Lessons · {N}"],
  moneyFactBus: ["SkiResort.Hub.MONEY_FACT[Bus]", "Depots {N} · guests by bus {GUESTS} · bill {RATE}"],
  moneyTicketsPrice: ["SkiResort.Hub.MONEY_TICKETS_PRICE", "Lift ticket price now: {PRICE}"],
  /* {NAME} = moneyTicketName or moneyTicketNameAuto, {PRICE} = the slider price (Money), {WORD} = the plain demand words (GUESTS_WORD / BUYERS_WORD) */
  moneyPriceLine: ["SkiResort.Hub.MONEY_PRICE_LINE", "{NAME} {PRICE} · {WORD}"],
  /* {MIN} = TICKET_AUTO_MIN */
  moneyPriceTipAuto: ["SkiResort.Hub.MONEY_PRICE_TIP[Auto]", "The automatic price is the attraction with everything open, at least {MIN}."],
  /* summer with a tram running: the sightseeing fare, half the ticket (hubRules.sightseeingFare) */
  moneyPriceLineTram: ["SkiResort.Hub.MONEY_PRICE_LINE[Tram]", "{NAME} {PRICE} · lift rides {FARE}"],
  /* summer without a tram: nothing sells rides */
  moneyPriceLineOffSeason: ["SkiResort.Hub.MONEY_PRICE_LINE[OffSeason]", "{NAME} {PRICE} · off-season"],
  /* the open season with no open trail and no tram running */
  moneyPriceLineSnow: ["SkiResort.Hub.MONEY_PRICE_LINE[Snow]", "{NAME} {PRICE} · waiting for snow"],
  /* the lesson slider's line ({WORD} = BUYERS_WORD, or MONEY_LESSON_LINE[More] below the default price) and its example ({FULL} = the default price) */
  moneyLessonLine: ["SkiResort.Hub.MONEY_LESSON_LINE", "Ski lesson {PRICE} · {WORD}"],
  moneyLessonTipExample: ["SkiResort.Hub.MONEY_LESSON_TIP[Example]", "At {PRICE}, about {PCT} fewer guests take a lesson than at {FULL}."],
  /* the slider's line ({PRICE} = the early price, the slider's) and, while the sale months are not known, the same with the Demand word */
  moneyPassLine: ["SkiResort.Hub.MONEY_PASS_LINE", "Season pass, early price {PRICE}"],
  /* the same while the price is automatic: the tooltip says how: {N} = PASS_AUTO_TICKETS, {TICKET} = the area's ticket. [AutoPart] when only a part of it counts (hubRules.autoTicket): the
   tooltip then says why, {MAX} = PASS_AUTO_MAX. The [Next] forms: this season's plan is locked and its sale is over, so the slider sets the next one. [Now]: it is locked
   and on sale: {PRICE} = the price in force, and moneyPassNext names the slider */
  moneyPassLineAuto: ["SkiResort.Hub.MONEY_PASS_LINE[Auto]", "Season pass {PRICE} · automatic"],
  moneyPassLineNow: ["SkiResort.Hub.MONEY_PASS_LINE[Now]", "Season pass {PRICE} · this season"],
  moneyPassLineNext: ["SkiResort.Hub.MONEY_PASS_LINE[Next]", "Next season's pass, early price {PRICE}"],
  moneyPassLineAutoNext: ["SkiResort.Hub.MONEY_PASS_LINE[AutoNext]", "Next season's pass {PRICE} · automatic"],
  moneyPassTipAutoWhole: ["SkiResort.Hub.MONEY_PASS_TIP[AutoWhole]", "The automatic price is {N} day tickets of {TICKET}."],
  moneyPassTipAutoPart: ["SkiResort.Hub.MONEY_PASS_TIP[AutoPart]", "The automatic price is {N} day tickets. It counts the ticket up to the best one here and the season's length. At most {MAX}."],
  /* the Net's pass row with its count: {N} = ResortLive.passesSoldMonth (Integer). The plain row above while the count is unknown. */
  moneyRowPassesSold: ["SkiResort.Hub.MONEY_ROW[PassesSold]", "Passes sold · {N}"],
  /* {PCT} = SALE_STEP_PCT (Percentage), {MONTH} = the last month at the early price, {PRICE2} = the stepped price (Money) */
  moneySaleTipStep: ["SkiResort.Hub.MONEY_SALE_TIP[Step]", "The price rises by {PCT} after {MONTH}, to {PRICE2}."],
  /* the season pass row's tooltip: {PRICE} = passIncomeSeason / passesSoldSeason (Money). Each pass keeps its sale's price. */
  moneyTipPassesAvg: ["SkiResort.Hub.MONEY_TIP[PassesAvg]", "Average price paid: {PRICE}. Each pass keeps the price of its sale."],
  moneyPassLineDemand: ["SkiResort.Hub.MONEY_PASS_LINE[Demand]", "Season pass, early price {PRICE} · {WORD}"],
  /* {FEE} = hubRules.destFee (Money), {PCT} = hubRules.destSharePct (Percentage), {PRICE} / {PRICE2} = the opening /
   stepped pass price (Money), {MONTH} / {MONTH2} = month names (hubRules.saleWindow) */
  moneyDestLine: ["SkiResort.Hub.MONEY_DEST_LINE", "Destination pass {FEE} a day · {PCT} of tourists"],
  /* the line under the pass slider: the price a household pays now ({PRICE}), the last month it holds and the word that judges it. [Fixed]
   once this season's plan is locked (a pass is sold): the slider then sets the next season's price */
  moneySaleOpening: ["SkiResort.Hub.MONEY_SALE_LINE[Opening]", "Current {PRICE} through {MONTH} · {WORD}"],
  moneySaleFixed: ["SkiResort.Hub.MONEY_SALE_LINE[Fixed]", "Fixed this season: {PRICE} through {MONTH} · {WORD}"],
  moneySaleClosed: ["SkiResort.Hub.MONEY_SALE_LINE[Closed]", "Next pass sale: {MONTH} to {MONTH2} · {WORD}"],
  /* {FULL} = hubRules.guestPriceFull or the pass price of the smallest budget (Money), {PRICE} = the slider price (Money),
   {PCT} = hubRules.fewerPct (Percentage, a multiple of 5), {N} = the times the ticket where the demand of the largest budget reaches 0 (Integer) */
  moneyPriceTipAbove: ["SkiResort.Hub.MONEY_PRICE_TIP[Above]", "Above {FULL}, guests on a tight budget stay away first."],
  moneyPriceTipAboveAll: ["SkiResort.Hub.MONEY_PRICE_TIP[AboveAll]", "Above {FULL}, fewer guests come."],   // a worth of 1: all budgets decide alike
  /* {FULL} = the party price check's full-demand price (hubRules.guestPartyPriceFull) */
  moneyPriceTipOutings: ["SkiResort.Hub.MONEY_PRICE_TIP[Outings]", "On an outing, almost all tourist groups stay up to {FULL}."],
  moneyPriceTipExample: ["SkiResort.Hub.MONEY_PRICE_TIP[Example]", "At {PRICE}, about {PCT} fewer guests ski than at {FULL}."],
  moneyPassTipAbove: ["SkiResort.Hub.MONEY_PASS_TIP[Above]", "Above {FULL}, fewer households buy a pass."],
  moneyPassTipExample: ["SkiResort.Hub.MONEY_PASS_TIP[Example]", "At {PRICE}, about {PCT} fewer households buy than at {FULL}."],
  moneyPassTipLimit: ["SkiResort.Hub.MONEY_PASS_TIP[Limit]", "Nobody buys a pass at {N} times the lift ticket price or more."],
  /* {PCT} = the plan's rise per step (Percentage) / ResortLive.valueLeftPct (Percentage); {PRICE} = the next plan's early price
   (Money), {MONTH} / {MONTH2} = its first and last sale month */
  moneyRiseLine: ["SkiResort.Hub.MONEY_RISE_LINE", "Each price rise +{PCT}"],
  moneyPassNext: ["SkiResort.Hub.MONEY_PASS_NEXT", "Next season: early {PRICE}, on sale {MONTH} to {MONTH2}"],
  /* {N} = the passes in force, {MAX} = the most the area sells this season (ResortLive.passLimit). {N} can be above it: passes sold before stay good */
  moneySaleOutTrails: ["SkiResort.Hub.MONEY_SALE_OUT[Trails]", "Sold out: {N} valid passes · trails and price allow {MAX}"],
  moneySaleOutLodges: ["SkiResort.Hub.MONEY_SALE_OUT[Lodges]", "Sold out: {N} valid passes · lodges and price allow {MAX}"],
  moneySaleOutLifts: ["SkiResort.Hub.MONEY_SALE_OUT[Lifts]", "Sold out: {N} valid passes · lifts and price allow {MAX}"],
  moneySaleTipRoom: ["SkiResort.Hub.MONEY_SALE_TIP[Room]", "A pass covers a household and ends when it leaves the city. Valid now: {N}. The sale stops at {MAX}."],
  moneyPassTipSeasonWorth: ["SkiResort.Hub.MONEY_PASS_TIP[SeasonWorth]", "A pass for this ski season is worth {PCT} of one for the map's own."],
  moneySaleTipValueLeft: ["SkiResort.Hub.MONEY_SALE_TIP[ValueLeft]", "A pass bought now is worth {PCT} of one for the whole season, so fewer households buy."],
  /* {FULL} = priceFullWith(the luxury tolerance 40) = 80 */
  buildTipLuxury: ["SkiResort.Hub.BUILD_TIP_LUXURY", "Luxury lodge. Ski days come in full numbers at any lift ticket price up to {FULL}."],
  moneyRowNatural: ["SkiResort.Hub.MONEY_ROW[Natural]", "Natural trails · {HA}"],
  moneyRowGrooming: ["SkiResort.Hub.MONEY_ROW[Grooming]", "Grooming · {HA} with snow"],
  moneyRowSnowmaking: ["SkiResort.Hub.MONEY_ROW[Snowmaking]", "Snowmaking · {HA} where the guns run"],
  moneyRowLights: ["SkiResort.Hub.MONEY_ROW[Lights]", "Lights · {HA} with snow"],
  moneyRowCatTracks: ["SkiResort.Hub.MONEY_ROW[CatTracks]", "Cat tracks · {HA} with guns on"],
  moneyRowLifts: ["SkiResort.Hub.MONEY_ROW[Lifts]", "Lifts · {N} · {LEN}"],
  // the reductions of SkiMoneyRules.LiftChargeBillingOf
  moneyTipLifts: ["SkiResort.Hub.MONEY_TIP[Lifts]", "{BASE} a month + {PERKM} per km per lift. A quarter: unfinished, no power. A tenth: no open trail, closed by you. A running tram pays in full. Full {FULL}, reduced {REDUCED}."],
  /*
   * MONEY_TIP[Lifts] when two or more lift types are offered (each has its own rates, and one MONEY_TIP_LIFT_RATE line per type
   * follows)
   */
  moneyTipLiftsTypes: ["SkiResort.Hub.MONEY_TIP[LiftsTypes]", "Each lift: its type's base a month + a rate per km. A quarter: unfinished, no power. A tenth: no open trail, closed by you. A running tram pays in full. Full {FULL}, reduced {REDUCED}."],
  moneyTipLiftRate: ["SkiResort.Hub.MONEY_TIP_LIFT_RATE", "{TYPE}: {BASE} per month + {PERKM} per km"],
  moneyTipBuildings: ["SkiResort.Hub.MONEY_TIP[Buildings]", "Upkeep {UPKEEP} · wages {WAGES} for {FILLED} of {JOBS} staff, at the Parks & Recreation budget."],
  buildLineRun: ["SkiResort.Hub.BUILD_LINE_RUN", "{NAME} · {FEE} + {PERHA} / ha"],
  buildLineCost: ["SkiResort.Hub.BUILD_LINE_COST", "{NAME} · {COST}"],
  buildLineLift: ["SkiResort.Hub.BUILD_LINE_LIFT", "{NAME} · about {PERKM} per km of line"],
  buildOnceRun: ["SkiResort.Hub.BUILD_ONCE_RUN", "{FEE} + {PERHA} per ha"],
  buildOnceLift: ["SkiResort.Hub.BUILD_ONCE_LIFT", "about {PERKM} per km of line"],
  buildMonthRun: ["SkiResort.Hub.BUILD_MONTH_RUN", "{RATE} / ha with snow"],
  buildStepAdd: ["SkiResort.Hub.BUILD_STEP_ADD", "{FEE} + {PERHA} / ha, {RATE} / ha / month"],
  buildStepNatural: ["SkiResort.Hub.BUILD_STEP_NATURAL", "{FEE} + {PERHA} / ha, no upkeep"],
  buildMonthLift: ["SkiResort.Hub.BUILD_MONTH_LIFT", "{BASE} per complete lift + {PERKM} per km of line"],
  // A net's rows (the fence): the price per length, as vanilla's asset panel gives a road's (buildTiles.tsx netFacts)
  buildNetCost: ["SkiResort.Hub.BUILD_NET_COST", "{PERKM} per km"],
  buildNetUpkeep: ["SkiResort.Hub.BUILD_NET_UPKEEP", "{PERKM} per km a month"],
  follow: ["SkiResort.Hub.FOLLOW", "Now showing {NAME}."],
  dockMore: ["SkiResort.Hub.DOCK_FMT[More]", "More options ({N})"],
  dockKey: ["SkiResort.Hub.DOCK_FMT[Key]", "Key: {KEY}"],
  // {MONTH} = monthName, {YEAR} = the game year as plain digits, {FROM}/{TO} = a season's years
  historyMonthYear: ["SkiResort.Hub.HISTORY_MONTH", "{MONTH} {YEAR}"],
  historySeason: ["SkiResort.Hub.HISTORY_SEASON", "Ski season {FROM}/{TO}"],
  historySeasonYear: ["SkiResort.Hub.HISTORY_SEASON_YEAR", "Ski season {YEAR}"],
  historyTipBefore: ["SkiResort.Hub.HISTORY_TIP[Before]", "{MONTH} {YEAR}: {N}"],
  historySeasonMonths: ["SkiResort.Hub.HISTORY_SEASON_MONTHS", "{N} of 12 months · the average month"],
  historyVs: ["SkiResort.Hub.HISTORY_VS", "vs {MONTH} {YEAR}"],
  /* {SEASON} = last season, "2025/26" (or "2025" where the season starts in January) */
  historySeasonVs: ["SkiResort.Hub.HISTORY_SEASON[Vs]", "vs {SEASON}"],
  /* {FROM} / {TO} = month names */
  historySeasonCompared: ["SkiResort.Hub.HISTORY_SEASON[Compared]", "The change compares {FROM} to {TO} with the same months of last season."],
  /* {A} / {B} = month names, {N} Integer */
  seasonMonthsTwo: ["SkiResort.Hub.SEASON_PAGE[MonthsTwo]", "{A} and {B}"],
  seasonMonthsRun: ["SkiResort.Hub.SEASON_PAGE[MonthsRun]", "{A} to {B}"],
  seasonMonthsCount: ["SkiResort.Hub.SEASON_PAGE[MonthsCount]", "{N} months"],
  /* {MONTHS} = one of the three above or a month name, {COST} / {MONEY} Money, {LIFT} = the lift's name */
  seasonFindNone: ["SkiResort.Hub.SEASON_PAGE[FindNone]", "{MONTHS}: no guests"],
  seasonFindFew: ["SkiResort.Hub.SEASON_PAGE[FindFew]", "{MONTHS}: {N} guests"],
  seasonFindEnd: ["SkiResort.Hub.SEASON_PAGE[FindEnd]", "To save about {MONEY}, end the season in {MONTH}."],
  seasonFindOpen: ["SkiResort.Hub.SEASON_PAGE[FindOpen]", "To save about {MONEY}, open the season in {MONTH}."],
  seasonFindLift: ["SkiResort.Hub.SEASON_PAGE[FindLift]", "{LIFT}: no open trail in {MONTHS}"],
  seasonFindNoPower: ["SkiResort.Hub.SEASON_PAGE[FindNoPower]", "{LIFT}: no power in {MONTHS}"],
  seasonFindDepot: ["SkiResort.Hub.SEASON_PAGE[FindDepot]", "Bus depot: no line to a lodge in {MONTHS}"],
  /* the Overview. {NAME} = a cost row's label */
  moneyPassNotGood: ["SkiResort.Hub.MONEY_PASS_ELSEWHERE", "Not good at {AREA}: a pass costs {PRICE} there."],
  starNow: ["SkiResort.Hub.STARS_FMT[Now]", "{N} of {GOAL}"],
  starMonths: ["SkiResort.Hub.STARS_FMT[Months]", "{N} of {GOAL} months"],
  starCount: ["SkiResort.Hub.STARS_FMT[Count]", "{N} of {MAX} stars"],
  starDone: ["SkiResort.Hub.STARS_FMT[Done]", "Already there: {LIST}"],
  starTipTrail: ["SkiResort.Hub.STARS_FMT[TipTrail]", "With a lift, from {LENGTH} on. A cat track does not count."],
  starTipLift: ["SkiResort.Hub.STARS_FMT[TipLift]", "Finished lifts from {LENGTH} on."],
  starTipHotel: ["SkiResort.Hub.STARS_FMT[TipHotel]", "At most {LENGTH} on foot from a lodge at a road."],
  starTipGood: ["SkiResort.Hub.STARS_FMT[TipGood]", "A good month: {N} guests, and lifts open {OPEN} of the time."],
  starTipGoodFull: ["SkiResort.Hub.STARS_FMT[TipGoodFull]", "A good month: {N} guests, lifts open {OPEN} of the time, and the area full in at most {FULL} of the daylight."],
  starMonthLine: ["SkiResort.Hub.STARS_FMT[MonthLine]", "{MONTH}: {N} guests, lifts open {OPEN}, full {FULL}. {WHY}"],
  starMonthFour: ["SkiResort.Hub.STARS_FMT[MonthFour]", "{MONTH}: {N} guests, lifts open {OPEN}. {WHY}"],
  starNoneLong: ["SkiResort.Hub.STARS_FMT[NoneLong]", "None from {LENGTH} on"],
  starMonthOld: ["SkiResort.Hub.STARS_FMT[MonthOld]", "{MONTH}: {N} guests. {WHY}"],
  areaKnown: ["SkiResort.Hub.KNOWN_FMT[Area]", "Known for: {LIST}"],
  knownTip: ["SkiResort.Hub.KNOWN_FMT[Tip]", "{PCT} more of its own guests come for each:"],
  knownTipExperts: ["SkiResort.Hub.KNOWN_FMT[Experts]", "More expert skiers: 2 black trails, a third of all trails, and {HEIGHT} of vertical."],
  knownTipBig: ["SkiResort.Hub.KNOWN_FMT[Big]", "More tourists: 8 lifts from {LENGTH} on, and {HEIGHT} of vertical."],
  goalLosses: ["SkiResort.Hub.GOALS_FMT[Losses]", "{N} so far"],
  goalFrom: ["SkiResort.Hub.GOALS_FMT[From]", "from {MONTH}"],
  goalTip: ["SkiResort.Hub.GOALS_FMT[Tip]", "Each goal brings {PCT} more skiers next season."],
  goalNow: ["SkiResort.Hub.GOALS_FMT[Now]", "Last season's goals: {PCT} more skiers now."],
  goalWord: ["SkiResort.Hub.GOALS_FMT[Word]", "Word of mouth: {PCT} more skiers in the new season"],
  goalWordSoFar: ["SkiResort.Hub.GOALS_FMT[WordSoFar]", "As it stands: {PCT} more skiers next season"],
  goalSnow: ["SkiResort.Hub.GOALS_FMT[Snow]", "Snow was short in {MONTH}."],
  cardBefore: ["SkiResort.Hub.SEASON_CARD_FMT[Before]", "{N} last season"],
  cardMore: ["SkiResort.Hub.SEASON_CARD_FMT[More]", "{N} more guests than before"],
  cardGuests: ["SkiResort.Hub.SEASON_CARD_FMT[Guests]", "{N} guests"],
  cardHint: ["SkiResort.Hub.SEASON_CARD_FMT[Hint]", "{N} guests. The season card is ready."],
  ovMore: ["SkiResort.Hub.OVERVIEW_FMT[More]", "More to look at: {N}"],
  newsNew: ["SkiResort.Hub.NEWS_FMT[New]", "News: {N} new"],
  newsResult: ["SkiResort.Hub.NEWS_FMT[Result]", "Season result: {N} guests"],
  newsStar: ["SkiResort.Hub.NEWS_FMT[Star]", "Star {N} earned"],
  newsGoals: ["SkiResort.Hub.NEWS_FMT[Goals]", "Season goals reached: {N} of {GOAL}"],
  newsFirstRide: ["SkiResort.Hub.NEWS_FMT[FirstRide]", "The first skier rode {NAME}"],
  newsDanger: ["SkiResort.Hub.NEWS_FMT[Danger]", "Avalanche danger closed trails on {N} days"],
  newsDangerMost: ["SkiResort.Hub.NEWS_FMT[DangerMost]", "Trails closed on the worst day: {N}"],
  newsPower: ["SkiResort.Hub.NEWS_FMT[Power]", "{NAME} had no power for {N} hours"],
  newsPowerOne: ["SkiResort.Hub.NEWS_FMT[PowerOne]", "{NAME} had no power for an hour"],
  newsPowerMonths: ["SkiResort.Hub.NEWS_FMT[PowerMonths]", "Months with power cuts: {N}"],
  newsBuildings: ["SkiResort.Hub.NEWS_FMT[Buildings]", "From {MONTH} {YEAR}, grooming needs a grooming shed and snowmaking a pump house"],
  newsLost: ["SkiResort.Hub.NEWS_FMT[Lost]", "Trails lost when a save was loaded: {N}"],
  // {MONTH} is the game's short month name
  ovUntil: ["SkiResort.Hub.OVERVIEW_FMT[Until]", "Put aside until {MONTH} {YEAR}"],
  ovUntilMore: ["SkiResort.Hub.OVERVIEW_FMT[UntilMore]", "Put aside until {MONTH} {YEAR}, or until there are more"],
  ovNoTrail: ["SkiResort.Hub.OVERVIEW_FMT[NoTrail]", "No open trail · {TEMP} at the top"],
  ovTemp: ["SkiResort.Hub.OVERVIEW_FMT[Temp]", "{TEMP} at the top"],
  ovTempRide: ["SkiResort.Hub.OVERVIEW_FMT[TempRide]", "{TEMP} at the top · last ride at {TIME}"],
  ovRide: ["SkiResort.Hub.OVERVIEW_FMT[Ride]", "Last ride at {TIME}"],
  ovPriceLeft: ["SkiResort.Hub.OVERVIEW_FMT[PriceLeft]", "{N} left because of the ticket price"],
  ovGuestsLoss: ["SkiResort.Hub.OVERVIEW_FMT[GuestsLoss]", "{PCT} fewer because of missed grooming"],
  ovGuestsSplit: ["SkiResort.Hub.OVERVIEW_FMT[GuestsSplit]", "Tourists {TOURISTS} · residents {RESIDENTS}"],
  ovLargest: ["SkiResort.Hub.OVERVIEW_FMT[Largest]", "Largest cost: {NAME}, {MONEY}"],
  ovWhyEfficiency: ["SkiResort.Hub.OVERVIEW_FMT[Efficiency]", "Efficiency {PCT}. At 100%: {N}"],
  ovWhyTrails: ["SkiResort.Hub.OVERVIEW_FMT[Trails]", "{OPEN} of {TOTAL} trails count"],
  toolSteepest: ["SkiResort.Hub.TOOL_CARD[Steepest]", "Steepest {SLOPE}"],
  toolAbout: ["SkiResort.Hub.TOOL_CARD[About]", "about {COST}"],
  /* {N} = the drawn trails that wait for Create (2 or more) */
  toolCostTrails: ["SkiResort.Hub.TOOL_CARD[CostTrails]", "Cost, {N} trails"],
  toolCostTracks: ["SkiResort.Hub.TOOL_CARD[CostTracks]", "Cost, {N} cat tracks"],
  toolSteepestAbout: ["SkiResort.Hub.TOOL_CARD[SteepestAbout]", "Steepest about {SLOPE}"],
  ovThrough: ["SkiResort.Hub.OVERVIEW_FMT[Through]", "through {MONTH}"],
  ovPassNext: ["SkiResort.Hub.OVERVIEW_FMT[PassNext]", "{MONEY} after {MONTH}"],
  ovFirstCost: ["SkiResort.Hub.OVERVIEW_FMT[FirstCost]", "About {MONEY} to a first ski day"],
  ovStepsDone: ["SkiResort.Hub.OVERVIEW_FMT[StepsDone]", "{N} of {TOTAL} done"],
  ovStepLiftWhat: ["SkiResort.Hub.OVERVIEW_FMT[StepLift]", "{TYPE}, {LEN}, two stations"],
  ovStepTrailWhat: ["SkiResort.Hub.OVERVIEW_FMT[StepTrail]", "Groomed, {AREA}"],
  ovStepLodge: ["SkiResort.Hub.OVERVIEW_FMT[StepLodge]", "A lodge within {DIST} of the trails"],
  ovStepMonths: ["SkiResort.Hub.OVERVIEW_FMT[StepMonths]", "The season starts in {N} months"],
  ovFirstRide: ["SkiResort.Hub.OVERVIEW_FMT[FirstRide]", "The first skier rides {NAME}"],
  lookGrooming: ["SkiResort.Hub.LOOK_FMT[Grooming]", "Trails missed tonight: {N}"],
  lookDangerWord: ["SkiResort.Hub.LOOK_FMT[Danger]", "Avalanche danger: {WORD}"],
  lookOtherArea: ["SkiResort.Hub.LOOK_FMT[OtherArea]", "In {AREA}"],
  mornWaiting: ["SkiResort.Hub.MORNING_FMT[Waiting]", "{SNOW} of new snow. {N} trails are closed."],
  mornWaitingOne: ["SkiResort.Hub.MORNING_FMT[WaitingOne]", "{SNOW} of new snow. 1 trail is closed."],
  mornBlasted: ["SkiResort.Hub.MORNING_FMT[Blasted]", "The patrol blasts {N} trails. They open at {TIME}."],
  mornBlastedOne: ["SkiResort.Hub.MORNING_FMT[BlastedOne]", "The patrol blasts 1 trail. It opens at {TIME}."],
  mornBare: ["SkiResort.Hub.MORNING_FMT[Bare]", "{SNOW} of new snow. No patrol covers {N} dangerous trails."],
  mornBareOne: ["SkiResort.Hub.MORNING_FMT[BareOne]", "{SNOW} of new snow. No patrol covers 1 dangerous trail."],
  mornQuiet: ["SkiResort.Hub.MORNING_FMT[Quiet]", "{N} trails will close for 2 hours later today."],
  mornBlastCount: ["SkiResort.Hub.MORNING_FMT[BlastCount]", "Trails to blast: {N}"],
  mornOpens: ["SkiResort.Hub.MORNING_FMT[Opens]", "opens {TIME}"],
  mornOpensCost: ["SkiResort.Hub.MORNING_FMT[OpensCost]", "opens {TIME}, {COST}"],
  lookUnserved: ["SkiResort.Hub.LOOK_FMT[Unserved]", "They score {PCT} until a lift reaches them."],
  /* {N} = the figure, Integer or Money */
  historySeasonBefore: ["SkiResort.Hub.HISTORY_SEASON[Before]", "Last season over the same months: {N}"],
  /* {MONTH} = month name, {N} = its guests (Integer) */
  historyBestValue: ["SkiResort.Hub.HISTORY_SEASON[BestValue]", "{MONTH} · {N}"],
  /* {N} Integer, {NET} signed Money */
  historyBestTip: ["SkiResort.Hub.HISTORY_SEASON[BestTip]", "{MONTH} {YEAR} had the most guests of the season: {N}. Its net: {NET}."],
  /* {N} = tickets sold (Integer) */
  historyAvgTicketTip: ["SkiResort.Hub.HISTORY_SEASON[AvgTicketTip]", "Lift ticket money of the season divided by the tickets sold: {N}. Pass holders buy no ticket."],
  /* {NAME} = the largest part's label, {PCT} = its share (Percentage) */
  historyMixTop: ["SkiResort.Hub.HISTORY_SEASON[MixTop]", "{NAME} {PCT}"],
  /* {AMOUNT} = Money, {PCT} = Percentage */
  historyMixPart: ["SkiResort.Hub.HISTORY_SEASON[MixPart]", "{AMOUNT} · {PCT}"],
  /* {PCT} = Percentage */
  historyPassShare: ["SkiResort.Hub.HISTORY_SEASON[PassShare]", "Passes: {PCT} of lift income"],
  // the Quick runs tool (QuickRunsControls.tsx). The MIX / CLUSTER / POD templates are also the tool tooltip's
  quickRegion: ["SkiResort.Hub.QUICK_REGION_LINE", "{N} corners · {AREA} of {MAX} · {V} vertical"],
  quickScanning: ["SkiResort.Hub.QUICK_SCANNING_LINE", "Scanning the region: {P}"],
  quickRejects: ["SkiResort.Hub.QUICK_REJECTS_LINE", "{N} lines dropped: {LIST}."],
  quickTotals: ["SkiResort.Hub.QUICK_TOTALS_LINE", "{N} of {M} trails · {T} cat tracks"],
  quickCost: ["SkiResort.Hub.QUICK_COST_LINE", "Trails cost {FEE} · {SKIERS} skiers a day"],
  quickPlanSize: ["SkiResort.Hub.QUICK_PLAN_SIZE", "Lifts: {L} · Trails: {T}"],
  quickPlanPrice: ["SkiResort.Hub.QUICK_PLAN_PRICE", "About {COST}"],
  quickPlanSkiers: ["SkiResort.Hub.QUICK_PLAN_SKIERS", "Skiers a day: {N}"],
  quickBatch: ["SkiResort.Hub.QUICK_BATCH_LINE", "Last build: {N} trails and cat tracks. Undo refunds the fee."],
  /** QUICK_WARN[NoSignSome] with its numbers (the warnings list holds only the key; N = quickRuns.unbound, M = quickRuns.enabled). */
  quickNoSignSome: ["SkiResort.Tooltip.QUICK_WARN[NoSignSome]", "About {N} of {M} trails have no Welcome Sign in range and will not count."],
  quickTreeCounts: ["SkiResort.Hub.QUICK_TREE_COUNTS", "{P} to plant · {R} to remove"],
  quickTreeCountsCost: ["SkiResort.Hub.QUICK_TREE_COUNTS_COST", "{P} to plant · {R} to remove · costs {FEE}"],
  quickTracksN: ["SkiResort.Tooltip.QUICK_TRACKS_N", "Cat tracks: {N}"],
  quickCluster: ["SkiResort.Tooltip.QUICK_CLUSTER", "Trails this lift serves: {N}"],
  quickPodBeginner: ["SkiResort.Tooltip.QUICK_POD[Beginner]", "Beginner lift here: {N} trails"],
  quickPodMid: ["SkiResort.Tooltip.QUICK_POD[MidStation]", "Mid-station here: {N} trails"],
  // Resort Planner: the plan and lift lines (the tooltip's too). {TYPE} = HUB_LOC lift type, {CLASS} / {VERDICT} = SENT_KEYS
  quickMixHonest: ["SkiResort.Tooltip.QUICK_MIX_HONEST", "Terrain: green {G}% · blue {B}% · black {K}%"],
  quickLiftLine: ["SkiResort.Tooltip.QUICK_LIFT_LINE", "{ID} · {TYPE} · {LENGTH} · {RISE} up"],
  quickBuildProgress: ["SkiResort.Tooltip.QUICK_BUILDING_PROGRESS", "Building cat tracks and trails {N} / {M}"],
  quickPlantProgress: ["SkiResort.Tooltip.QUICK_PLANTING_PROGRESS", "Planting trees {N} / {M}"],
  quickRemoveProgress: ["SkiResort.Tooltip.QUICK_REMOVING_PROGRESS", "Removing trees {N} / {M}"],
  // the plan sheet's lifts total, progress, row line and the state formats ({WHY} = a QUICK_LIFT_WHY text from SENT_KEYS)
  quickLiftsTotal: ["SkiResort.Hub.QUICK_LIFTS_TOTAL", "{N} of {M} lifts to build · about {COST}"],
  quickLiftsNext: ["SkiResort.Hub.QUICK_LIFTS_NEXT[Many]", "Next: a road or a wire with power for {N} base stations"],
  quickBuildingLift: ["SkiResort.Tooltip.QUICK_BUILDING_LIFT", "Building lift {N} / {M}"],
  quickStoppingLift: ["SkiResort.Tooltip.QUICK_STOPPING_LIFT", "Stopping after lift {N} / {M}"],
  quickSheetLine: ["SkiResort.Tooltip.QUICK_SHEET_LINE", "{ID} · {TYPE} · {LENGTH} · {RISE} up · {COST}"],
  quickLiftPlacedWhy: ["SkiResort.Tooltip.QUICK_LIFT_STATE[StationsPlacedWhy]", "Stations placed, no line: {WHY}"],
  quickLiftRefused: ["SkiResort.Tooltip.QUICK_LIFT_STATE[Refused]", "Not built: {WHY}"],
  quickLiftFitting: ["SkiResort.Tooltip.QUICK_LIFT_STATE[NeedsFitting]", "Towers need fitting by hand: {WHY}"],
  quickLiftBuiltFlagged: ["SkiResort.Tooltip.QUICK_LIFT_STATE[BuiltFlagged]", "Built. Tower {TOWER} bends the rope {BEND} degrees, its limit is {CAP}."],
  quickLiftFlaggedAt: ["SkiResort.Tooltip.QUICK_LIFT_STATE[FlaggedAt]", "Builds flagged. Tower {TOWER} bends the rope {BEND} degrees, its limit is {CAP}."],
  quickLiftFittingAt: ["SkiResort.Tooltip.QUICK_LIFT_STATE[FittingAt]", "Towers need fitting by hand. Tower {TOWER} bends the rope {BEND} degrees, its limit is {CAP}."],
  quickLiftFlagTip: ["SkiResort.Hub.QUICK_LIFT_FLAG_TIP", "Tower {TOWER} stands {ALONG} from the base station. The rope bends more there than its wheels can follow."],
  /* Old-run conversion */
  convertIntro: ["SkiResort.Hub.CONVERT_FMT[Intro]", "Old runs in this save: {N}"],
  convertPreparing: ["SkiResort.Hub.CONVERT_FMT[Preparing]", "Planning run {DONE} of {TOTAL}"],
  convertCorridors: ["SkiResort.Hub.CONVERT_FMT[Corridors]", "One trail each: {N}"],
  convertNetworks: ["SkiResort.Hub.CONVERT_FMT[Networks]", "Trails with branches: {N} runs, {T} trails"],
  convertBowls: ["SkiResort.Hub.CONVERT_FMT[Bowls]", "Bowls: {N}"],
  convertLost: ["SkiResort.Hub.CONVERT_FMT[Lost]", "Cannot convert: {N}. Keep trails pays back {MONEY}."],
  convertBands: ["SkiResort.Hub.CONVERT_FMT[Bands]", "Ratings kept: {N}"],
  convertBackupName: ["SkiResort.Hub.CONVERT_FMT[BackupName]", "Backup save: {NAME}"],
  convertReviewRuns: ["SkiResort.Hub.CONVERT_FMT[ReviewRuns]", "Converted runs: {N}, now {T} trails"],
  convertRowLost: ["SkiResort.Hub.CONVERT_FMT[RowLost]", "{NAME}: cannot convert, pays back {MONEY}"],
  convertRowBowl: ["SkiResort.Hub.CONVERT_FMT[RowBowl]", "{NAME}: becomes a bowl"],
  convertRowBowlFeatures: ["SkiResort.Hub.CONVERT_FMT[RowBowlFeatures]", "{NAME}: becomes a bowl, without its snow guns and lights"],
  convertRowBand: ["SkiResort.Hub.CONVERT_FMT[RowBand]", "{NAME}: keeps {BAND}, the new shape reads {SHAPE}"],
  convertMore: ["SkiResort.Hub.CONVERT_FMT[More]", "{N} more runs"],
  convertTrailsLost: ["SkiResort.Hub.CONVERT_FMT[TrailsLost]", "Trails lost in a load by an older version: {N}"],
  /* the trail map, a trail's snow lines, the lift rows' last ride */
  mapTitle: ["SkiResort.Hub.TRAIL_MAP_FMT[Title]", "Trail map: {NAME}"],
  /* a terrain park trail's facts line (RunRow.parkFeatures / parkStanding / parkUpkeep) */
  parkFacts: ["SkiResort.Hub.TRAIL_PARK_FMT[Facts]", "{N} features, {S} standing, upkeep {MONEY} a month"],
  parkFactsOne: ["SkiResort.Hub.TRAIL_PARK_FMT[FactsOne]", "1 feature, {S} standing, upkeep {MONEY} a month"],
  parkFactsNone: ["SkiResort.Hub.TRAIL_PARK_FMT[FactsNone]", "No features yet"],
  /* why a built feature waits (RunRow.parkWait): the snow under it now and the open depth it stands at, in the player's depth unit */
  parkWaitSnow: ["SkiResort.Hub.TRAIL_PARK_FMT[WaitSnow]", "Waits for snow: {NOW} now, stands at {NEED}"],
  parkWaitSnowNew: ["SkiResort.Hub.TRAIL_PARK_FMT[WaitSnowNew]", "Waits for snow: stands at {NEED}"],
  parkFactsKept: ["SkiResort.Hub.TRAIL_PARK_FMT[Kept]", "{N} features kept while off, not built and not billed"],
  mapNames: ["SkiResort.Hub.TRAIL_MAP_FMT[Names]", "{N} names not shown"],
  mapNamesOne: ["SkiResort.Hub.TRAIL_MAP_FMT[NamesOne]", "1 name not shown"],
  mapMore: ["SkiResort.Hub.TRAIL_MAP_FMT[More]", "{N} more trails and lifts not shown"],
  mapMoreOne: ["SkiResort.Hub.TRAIL_MAP_FMT[MoreOne]", "1 more trail or lift not shown"],
  mapAreaEmpty: ["SkiResort.Hub.TRAIL_MAP_AREA[Empty]", "Area {N}"],
  mapStatCapacity: ["SkiResort.Hub.TRAIL_MAP_FMT[Capacity]", "{CAP}/h"],
  mapServiceLodges: ["SkiResort.Hub.TRAIL_MAP_FMT[Lodges]", "Lodges: {N}"],
  mapServiceParkingLots: ["SkiResort.Hub.TRAIL_MAP_FMT[ParkingLots]", "Parking: {N} spaces"],
  mapServiceParkingStreet: ["SkiResort.Hub.TRAIL_MAP_FMT[ParkingStreet]", "{N} on the street"],
  mapServiceLit: ["SkiResort.Hub.TRAIL_MAP_FMT[Lit]", "Lit trails: {N}"],
  /* Save as picture */
  mapExportSaved: ["SkiResort.Hub.TRAIL_MAP_EXPORT_NOTE[Saved]", "Saved to Screenshots: {FILE}"],
  mapExportSavedTwo: ["SkiResort.Hub.TRAIL_MAP_EXPORT_NOTE[SavedTwo]", "Saved to Screenshots: {FILE} and {LIST}"],
  mapExportFile: ["SkiResort.Hub.TRAIL_MAP_EXPORT_FILE", "{NAME} trail map {DATE}"],
  mapExportFileList: ["SkiResort.Hub.TRAIL_MAP_EXPORT_FILE_LIST", "{NAME} trail list {DATE}"],
  mapExportMoreLifts: ["SkiResort.Hub.TRAIL_MAP_EXPORT_FMT[MoreLifts]", "{N} more lifts"],
  mapExportRide: ["SkiResort.Hub.TRAIL_MAP_EXPORT_FMT[Ride]", "{M} min"],
  mapExportSeats: ["SkiResort.Hub.TRAIL_MAP_EXPORT_FMT[Seats]", "{SEATS}-seat {TYPE}"],
  mapExportSeason: ["SkiResort.Hub.TRAIL_MAP_EXPORT_FMT[Season]", "Winter {YEARS}"],
  runThin: ["SkiResort.Hub.RUN_SNOW_FMT[Thin]", "Too thin to ski: {M} in {N} stretches"],
  runThinOne: ["SkiResort.Hub.RUN_SNOW_FMT[ThinOne]", "Too thin to ski: {M} in one stretch"],
  runIcy: ["SkiResort.Hub.RUN_SNOW_FMT[Icy]", "Icy: {M}"],
  runGunsNoPump: ["SkiResort.Hub.RUN_GUNS[NoPump]", "Snow guns off: no pump free, number {N} in line"],
  runGunsPart: ["SkiResort.Hub.RUN_GUNS[Part]", "Snow guns: making snow on {PCT} of the trail"],
  runGroomPart: ["SkiResort.Hub.RUN_GROOMED[Part]", "{PCT} of the trail groomed: no groomer free for the rest"],
  liftLastRide: ["SkiResort.Hub.LIFT_FMT[LastRide]", "Last ride {TIME}"],
  /* The lift row's clock while it takes riders (its posted last ride) and while it is closed for the night before any ride */
  liftOpens: ["SkiResort.Hub.LIFT_FMT[Opens]", "Opens {TIME}"],
  liftClosedControlUntil: ["SkiResort.Hub.LIFT_CLOSED[Control]", "Avalanche control until {TIME}"],
  /* Line 2 of a lift that runs but gets no riders (the reason is its tooltip's and the band's) */
  liftDetailNoRiders: ["SkiResort.Hub.LIFT_FMT[NoRiders]", "{CAP} skiers/h · no riders"],
  /* a tram open in summer (hubRules.liftLine2Shown) */
  liftDetailSightseeing: ["SkiResort.Hub.LIFT_FMT[Sightseeing]", "{CAP} riders/h · sightseeing"],
  /* The status line while no lift runs and at least one is closed for the night; {TIME} = the first chair */
  statusLineNight: ["SkiResort.Hub.STATUS_LINE_NIGHT", "Closed for the night · opens {TIME}"],
  /* the summer status line; {MONTH} = the month the ski season opens (hubRules.seasonOpenMonth) */
  statusLineSummer: ["SkiResort.Hub.STATUS_LINE_SUMMER", "Closed for the summer · opens in {MONTH}"],
  /* the open season with no open trail; {TEMP} = the day average at the top of the highest trail (ResortLive.topTempC). Not known: statusLineSnow */
  statusLineSnowTemp: ["SkiResort.Hub.STATUS_LINE_SNOW[Temp]", "Closed: waiting for snow · {TEMP} at the top"],
  /* one or two months before the open season (hubRules.todayAutumn): never the summer word in the fall */
  statusLineOffSeason: ["SkiResort.Hub.STATUS_LINE_OFF_SEASON", "Closed for the season · opens in {MONTH}"],
  /* skier levels and the Today card */
  skiersMissingTip: ["SkiResort.Hub.SKIERS_FMT[MissingTip]", "{N} skiers at the {LEVEL} level found no trail of their level from a lift top today. They skied easier trails."],
  skiersAdvancedPlus: ["SkiResort.Hub.SKIERS_FMT[AdvancedPlus]", "Advanced or expert: {N}"],
  riderSkis: ["SkiResort.Hub.RIDER_FMT[Skis]", "{LEVEL} skier"],
  riderBoard: ["SkiResort.Hub.RIDER_FMT[Board]", "{LEVEL} snowboarder"],
  /* the skier card's rides with their vertical, and a ticket with a ski lesson */
  skierCardRidesVertical: ["SkiResort.Hub.SKIER_CARD_FMT[RidesVertical]", "{N} rides · {VERTICAL} vertical"],
  skierCardRidesVerticalOne: ["SkiResort.Hub.SKIER_CARD_FMT[RidesVerticalOne]", "1 ride · {VERTICAL} vertical"],
  skierCardRidesOnly: ["SkiResort.Hub.SKIER_CARD_FMT[RidesOnly]", "{N} rides"],
  skierCardTicketLesson: ["SkiResort.Hub.SKIER_CARD_FMT[TicketLesson]", "{TICKET}, ski lesson"],
  /* The Lifts row in every mix of running, closed and stopped lifts (hubRules.todayLifts) */
  todayNightStopped: ["SkiResort.Hub.TODAY_FMT[NightStopped]", "Closed for the night · {N} stopped"],
  todayAllClosedStopped: ["SkiResort.Hub.TODAY_FMT[AllClosedStopped]", "Closed · {N} stopped"],
  /* the Lifts row when every stopped lift has no power: the lift list's word (D8) */
  todayNightNoPower: ["SkiResort.Hub.TODAY_FMT[NightNoPower]", "Closed for the night · no power: {N}"],
  todayAllClosedNoPower: ["SkiResort.Hub.TODAY_FMT[AllClosedNoPower]", "Closed · no power: {N}"],
  /* every lift open, some get no skiers (LIFT_FEED NoWayIn / OnlyFromUnfed) */
  todayAllOpenNoRiders: ["SkiResort.Hub.TODAY_FMT[AllOpenNoRiders]", "All open · {N} without riders"],
  todayOfTotal: ["SkiResort.Hub.TODAY_FMT[OfTotal]", "{N} of {TOTAL}"],
  /* Groomed last night, of the trails the groomers can groom */
  todayDangerSnow: ["SkiResort.Hub.TODAY_FMT[DangerSnow]", "{WORD}: new snow"],
  todayDangerWarm: ["SkiResort.Hub.TODAY_FMT[DangerWarm]", "{WORD}: warm spell"],
  todayGroomedOf: ["SkiResort.Hub.TODAY_FMT[GroomedOf]", "{N} of {TOTAL} groomable trails"],
  todayYesterday: ["SkiResort.Hub.TODAY_FMT[Yesterday]", "Yesterday: {N}"],
  todayBusiestTip: ["SkiResort.Hub.TODAY_FMT[BusiestTip]", "{NAME}: {N} rides today."],
  /* {NAME} = the lodge (its seat row's name), {N} = the most skiers eating there at once, {TIME} = when that was first reached */
  todayLunchesTip: ["SkiResort.Hub.TODAY_FMT[LunchesTip]", "Busiest: {NAME}, {N} eating at once at {TIME}."],
  todayLineTip: ["SkiResort.Hub.TODAY_FMT[LineTip]", "{N} in line, at {TIME}."],
  todayMoreEvents: ["SkiResort.Hub.TODAY_FMT[MoreEvents]", "{N} more events today"],
  todayDayTip: ["SkiResort.Hub.TODAY_FMT[DayTip]", "A ski day ends at {TIME}, so at night this card shows the day that just ended."],
  todaySummer: ["SkiResort.Hub.TODAY_FMT[Summer]", "The lifts are closed for the summer. The ski season can open in {MONTH}."],
  /* the summer note while a tram runs (a Shuttle lift runs with no open trail: sightseeing) */
  todaySummerTram: ["SkiResort.Hub.TODAY_FMT[SummerTram]", "Only sightseeing lifts are open in summer. The ski season can open in {MONTH}."],
  /* the off-season note one or two months before the open season (hubRules.todayAutumn), and with a tram running */
  todayAutumn: ["SkiResort.Hub.TODAY_FMT[Autumn]", "The ski season can open in {MONTH}."],
  todayAutumnTram: ["SkiResort.Hub.TODAY_FMT[AutumnTram]", "Only sightseeing lifts are open. The ski season can open in {MONTH}."],
  todayEventNoPower: ["SkiResort.Hub.TODAY_EVENT[NoPower]", "{NAME} stopped: no power"],
  todayEventPowerBack: ["SkiResort.Hub.TODAY_EVENT[PowerBack]", "{NAME} open again"],
  todayEventTrailThin: ["SkiResort.Hub.TODAY_EVENT[TrailThin]", "{NAME} closed: thin snow"],
  todayEventTrailBack: ["SkiResort.Hub.TODAY_EVENT[TrailBack]", "{NAME} open again"],
  todayEventNewLift: ["SkiResort.Hub.TODAY_EVENT[NewLift]", "New lift: {NAME}"],
  receiptDiminishingTip: ["SkiResort.Hub.RECEIPT_FMT[DiminishingTip]", "{K} × the square root of {SUM} = {TERRAIN}. Four times the sum gives twice the points."],
  /* mountain hazards in the hub */
  mountainPatrolSize: ["SkiResort.Hub.MOUNTAIN_FMT[PatrolSize]", "A patrol hut covers {AREA} of trails, an HQ twice as much."],
  mountainPatrolLever: ["SkiResort.Hub.MOUNTAIN_FMT[PatrolLever]", "To cover more trails, build a patrol hut or HQ within {DIST} of their tops."],
  /* the status line's lodge step (NEXT_LINE1 holds the others); {DIST} = hubRules.SLOPESIDE_M in the player's length unit */
  nextLodge: ["SkiResort.Hub.NEXT[Lodge]", "To get ski-day guests, build a lodge within {DIST} of the trails."],
  /* a merged building out of its area's reach (buildingRules.buildingStateTip "tooFar"); {DIST} = hubRules.SLOPESIDE_M in the player's unit */
  buildingsTipTooFar: ["SkiResort.Hub.BUILDINGS_TIP[TooFar]", "Only within {DIST} of the trails and lifts."],
  /* the grooming shed and pump house folds; the notice at the top of the panel ({MONTH} = monthName(operations.startMonth)) */
  seasonMap: ["SkiResort.Hub.SEASON_FMT[Map]", "The map's own months are {FROM} to {TO}."],
  opsGuestLossMore: ["SkiResort.Hub.OPERATIONS_FMT[GuestLossMore]", "{N} more trails"],
  opsCount: ["SkiResort.Hub.OPERATIONS_FMT[Count]", "{N} of {MAX}"],
  opsBuy: ["SkiResort.Hub.OPERATIONS_FMT[Buy]", "Buy one: {COST}"],
  opsSell: ["SkiResort.Hub.OPERATIONS_FMT[Sell]", "Sell one: {COST}"],
  trailGroundCost: ["SkiResort.Hub.TRAIL_GROUND_COST", "Costs {COST}."],
  opsAddGuns: ["SkiResort.Hub.OPERATIONS_FMT[AddGuns]", "Add snow guns: {COST}"],
  opsNoGunsSome: ["SkiResort.Hub.OPERATIONS_FMT[NoGunsSome]", "Snowmaking is off on {N} trails."],
  opsGunsClosed: ["SkiResort.Hub.OPERATIONS_FMT[GunsClosed]", "Closed trails left out: {N}"],
  opsFeed: ["SkiResort.Hub.OPERATIONS_FMT[Feed]", "With this, snow guns on {AREA}. The pumps feed {CAN} at {TEMP}."],
  opsFeedOff: ["SkiResort.Hub.OPERATIONS_FMT[FeedOff]", "With this, snow guns on {AREA}. The pump house is deactivated."],
  dockGunsSome: ["SkiResort.Hub.DOCK_GUNS[Some]", "On for {N} of {MAX} new trails."],
  opsGroomerTip: ["SkiResort.Hub.OPERATIONS_FMT[GroomerTip]", "A groomer does about {AREA} a night, less on trails far from the shed. Upkeep {COST}."],
  opsPumpTip: ["SkiResort.Hub.OPERATIONS_FMT[PumpTip]", "A pump feeds the guns of {AREA} at {TEMP}. Upkeep {COST}."],
  opsPumpEach: ["SkiResort.Hub.OPERATIONS_FMT[PumpEach]", "One pump at {TEMP}"],
  opsColdTip: ["SkiResort.Hub.OPERATIONS_FMT[ColdTip]", "Colder air makes more snow: {WARM} a pump at {WARMTEMP}, {COLD} at {COLDTEMP} and colder."],
  opsNotice: ["SkiResort.Hub.OPERATIONS_NOTICE[Text]", "From next season ({MONTH}), grooming needs a grooming shed and snowmaking a pump house."],
  /* the rule distances in the player's length unit (hubRules SLOPESIDE_M, RULE_DIST_M; test-hub-rules T-units.3 / .4). {DIST} = the
   * one distance; {PARK} / {WALK}, {LIFT} / {TRAIL} where a text names two. Moved here from HUB_LOC (an entry with a placeholder lives in
   * HUB_FMT only). */
  buildHintLodge: ["SkiResort.Hub.BUILD_HINT_LODGE", "Ski-day guests only use lodges within {DIST} of trails or stations."],
  problemTipNoLodge: ["SkiResort.Hub.PROBLEM_TIP[NoLodge]", "Ski days need any lodge within {DIST} of the trails or lift stations. With no lodge, attraction is 0."],
  problemTipLodgeNotSlopeside: ["SkiResort.Hub.PROBLEM_TIP[LodgeNotSlopeside]", "Ski-day guests only go to a lodge within {DIST} of this ski area's trails or lift stations."],
  skiDaysTipNoLodge: ["SkiResort.Hub.SKI_DAYS_TIP[NoLodge]", "Needs an active lodge within {DIST} of trails or stations, with a road or a cat track. The Hut and Summit need neither."],
  problemTipNoParkingNearLodge: ["SkiResort.Hub.PROBLEM_TIP[NoParkingNearLodge]", "No car spaces within {PARK}. Tourists from outside the city drive here, so none arrive. Hotel guests within {WALK} walk."],
  guestsTipCarSpaces: ["SkiResort.Hub.GUESTS_TIP[CarSpaces]", "Street, lot and garage spaces within {DIST} of this lodge. Tourists use them."],
  guestsTipCarSpacesAll: ["SkiResort.Hub.GUESTS_TIP[CarSpacesAll]", "Street, lot and garage spaces within {DIST} of the active road lodges, each counted once. A lodge's row can count a shared space twice."],
  skiDaysTipParking: ["SkiResort.Hub.SKI_DAYS_TIP[Parking]", "Guests who drive need free parking within {DIST} of a road lodge. Add parking there for more of them."],
  problemTipSummitLodgeNotLiftServed: ["SkiResort.Hub.PROBLEM_TIP[SummitLodgeNotLiftServed]", "To raise their score while every trail is closed, end a working lift within {LIFT} of them, or serve a trail within {TRAIL}."],
  buildTipRoadOptional: ["SkiResort.Hub.BUILD_TIP_ROAD_OPTIONAL", "Needs a road, or a cat track within {DIST} linked to a road lodge or bus depot. A cat track brings utilities, not guests."],
  buildTipPatrol: ["SkiResort.Hub.BUILD_TIP_PATROL", "Within {DIST}, <icon:black> and <icon:dblack> trails score 15% more. Trails there without a lift still score at least 70%."],
  buildTipCannon: ["SkiResort.Hub.BUILD_TIP_CANNON", "It reaches {DIST} and needs a patrol building in the ski area. Gas costs {COST} a trail, each morning it fires."],
  slopeOverlayTip: ["SkiResort.Hub.SLOPE_OVERLAY_TIP", "Slope within {DIST} of the cursor: <icon:green> under 25%, <icon:blue> to 40%, <icon:black> to 60%, <icon:dblack> above."],
  slopeOverlayTipEu: ["SkiResort.Hub.SLOPE_OVERLAY_TIP[European]", "Slope within {DIST} of the cursor: green under 15%, blue to 25%, red to 40%, black to 60%, ski route above."],
  /* a C#-sent status (quickRuns.status) with a rule distance: {DIST} = RULE_DIST_M.plannerScanSide (C# PlanGeometry.MaxScanSideM). Moved
   * here from SENT_KEYS: NoticeLines fills it, every other status stays a plain sent key. */
  quickStatusTooLarge: ["SkiResort.Tooltip.QUICK_STATUS[TooLarge]", "Over the size limit shown beside it, or wider than about {DIST} across."],
  todayEventPowderRush: ["SkiResort.Hub.TODAY_EVENT[PowderRush]", "Powder rush: {N} skiers in line at {NAME}"],
  todayEventControl: ["SkiResort.Hub.TODAY_EVENT[Control]", "Avalanche control: {N} trails open late"],
  todayEventHazardClosed: ["SkiResort.Hub.TODAY_EVENT[HazardClosed]", "{NAME} closed: avalanche danger"],
  todayEventAvalanche: ["SkiResort.Hub.TODAY_EVENT[Avalanche]", "Avalanche on {NAME}"],
  /* a daytime slide; the kind 13 event count = the skiers it hurt (0 for a morning slide: the plain line) */
  todayEventAvalancheHurt: ["SkiResort.Hub.TODAY_EVENT[AvalancheHurt]", "Avalanche on {NAME} injured {N} skiers"],
  todayEventAvalancheHurtOne: ["SkiResort.Hub.TODAY_EVENT[AvalancheHurtOne]", "Avalanche on {NAME} injured a skier"],
  todayEventLiftDebris: ["SkiResort.Hub.TODAY_EVENT[LiftDebris]", "{NAME} closed: avalanche debris"],
  todayEventBuildingsLost: ["SkiResort.Hub.TODAY_EVENT[BuildingsLost]", "Avalanche below {NAME} destroyed {N} buildings"],
  todayEventBuildingsLostOne: ["SkiResort.Hub.TODAY_EVENT[BuildingsLostOne]", "Avalanche below {NAME} destroyed a building"],
  todayEventBlast: ["SkiResort.Hub.TODAY_EVENT[Blast]", "The ski patrol blasted {N} trails"],
  todayEventCannon: ["SkiResort.Hub.TODAY_EVENT[Cannon]", "The avalanche cannons cleared {N} trails"],
  todayEventMapSlide: ["SkiResort.Hub.TODAY_EVENT[MapSlide]", "Avalanche above {NAME} destroyed {N} buildings"],
  todayEventMapSlideOne: ["SkiResort.Hub.TODAY_EVENT[MapSlideOne]", "Avalanche above {NAME} destroyed a building"],
  todayEventMapSlideDamage: ["SkiResort.Hub.TODAY_EVENT[MapSlideDamage]", "Avalanche above {NAME}: buildings damaged"],
  runHazardControl: ["SkiResort.Hub.RUN_HAZARD[Control]", "Closed for avalanche control until {TIME}."],
  runHazardLever: ["SkiResort.Hub.RUN_HAZARD[Lever]", "To open it sooner, put a patrol hut or HQ within {DIST} of its top."],
  runHazardDebrisTime: ["SkiResort.Hub.RUN_HAZARD[DebrisTime]", "Buried by an avalanche. The debris is cleared at {TIME}."],
  runHazardLevel: ["SkiResort.Hub.RUN_HAZARD[Level]", "Avalanche danger: {LEVEL}"],
  problemHazardClosed: ["SkiResort.Hub.PROBLEM[HazardClosed]", "Trails closed for avalanche danger: {N}"],
  problemHazardDebris: ["SkiResort.Hub.PROBLEM[HazardDebris]", "Trails buried by an avalanche: {N}"],
  liftServiceWhy: ["SkiResort.Hub.LIFT_SERVICE_FMT[Why]", "{WORD}: {REASON}"],
  todayEventStormStop: ["SkiResort.Hub.TODAY_EVENT[StormStop]", "{NAME} closed: storm"],
  todayEventStormOver: ["SkiResort.Hub.TODAY_EVENT[StormOver]", "{NAME} open again: storm over"],
  /* the area's avalanche danger word moved in lift hours (SKI_DAY_EVENT.DangerChange); {WORD} = the new danger word */
  todayEventDangerUp: ["SkiResort.Hub.TODAY_EVENT[DangerUp]", "Avalanche danger up: {WORD}"],
  todayEventDangerDown: ["SkiResort.Hub.TODAY_EVENT[DangerDown]", "Avalanche danger down: {WORD}"],
  /* the cut-off state line with the street, the slide's roads, the evening sweep */
  skiDaysCutOff: ["SkiResort.Hub.SKI_DAYS[CutOff]", "Cut off: avalanche debris on {ROAD}"],
  todayEventRoadDebris: ["SkiResort.Hub.TODAY_EVENT[RoadDebris]", "Debris on {NAME}: cars slowed until cleared"],
  todayEventRoadDebrisMore: ["SkiResort.Hub.TODAY_EVENT[RoadDebrisMore]", "Debris on {N} roads: cars slowed until cleared"],
  todayEventRoadClear: ["SkiResort.Hub.TODAY_EVENT[RoadClear]", "Avalanche debris cleared from {NAME}"],
  todayEventRoadClearMore: ["SkiResort.Hub.TODAY_EVENT[RoadClearMore]", "Avalanche debris cleared from {N} roads"],
  todayEventSweep: ["SkiResort.Hub.TODAY_EVENT[Sweep]", "Evening sweep: {N} of {TOTAL} trails swept"],
  todayEventStormEasing: ["SkiResort.Hub.TODAY_EVENT[StormEasing]", "{NAME} open again: storm easing"],
  todayEventRidersReleased: ["SkiResort.Hub.TODAY_EVENT[RidersReleased]", "{NAME}: {N} riders evacuated"],
  todayEventRidersReleasedOne: ["SkiResort.Hub.TODAY_EVENT[RidersReleasedOne]", "{NAME}: a rider evacuated"],
  todayEventSweepStart: ["SkiResort.Hub.TODAY_EVENT[SweepStart]", "Evening sweep under way: {N} trails"],
  todayLiftsRunning: ["SkiResort.Hub.TODAY_FMT[LiftsRunning]", "{RUN} of {ALL} running"],
  todayLiftsRunningOne: ["SkiResort.Hub.TODAY_FMT[LiftsRunningOne]", "{RUN} of {ALL} running · {A}"],
  todayLiftsRunningTwo: ["SkiResort.Hub.TODAY_FMT[LiftsRunningTwo]", "{RUN} of {ALL} running · {A} · {B}"],
  todayLiftsRunningThree: ["SkiResort.Hub.TODAY_FMT[LiftsRunningThree]", "{RUN} of {ALL} running · {A} · {B} · {C}"],
  todayReasonStorm: ["SkiResort.Hub.TODAY_FMT[ReasonStorm]", "{N} storm hold"],
  todayReasonNoPower: ["SkiResort.Hub.TODAY_FMT[ReasonNoPower]", "{N} no power"],
  todayReasonDebris: ["SkiResort.Hub.TODAY_FMT[ReasonDebris]", "{N} debris"],
  todayReasonStopped: ["SkiResort.Hub.TODAY_FMT[ReasonStopped]", "{N} stopped"],
  todayReasonClosed: ["SkiResort.Hub.TODAY_FMT[ReasonClosed]", "{N} closed"],
  todayReasonOther: ["SkiResort.Hub.TODAY_FMT[ReasonOther]", "{N} other"],
  liftRunsUntil: ["SkiResort.Hub.LIFT_FMT[RunsUntil]", "Open until {TIME}"],
  todayTipFewRides: ["SkiResort.Hub.TODAY_TIP_FMT[FewRides]", "Shown once the lifts here have {N} rides today."],
  /* the sweep line's tooltip, the patrol staff called in from home for it (SkiDayEvent.extra; 0 shows nothing) */
  todaySweepCalledIn: ["SkiResort.Hub.TODAY_FMT[SweepCalledIn]", "Patrollers called in from home tonight: {N}"],
} as const;

/* STATUS_WORD by hubRules.statusWord. */
export const STATUS_WORD: Readonly<Record<StatusWord, LocEntry>> = {
  open: ["SkiResort.Hub.STATUS_WORD[Open]", "Open"],
  partly: ["SkiResort.Hub.STATUS_WORD[Partly]", "Patchy"],
  closed: ["SkiResort.Hub.STATUS_WORD[Closed]", "Closed"],
};

/* The Quick runs "lines dropped" reasons, index = QuickRunsState.rejects bucket (QuickRunsRules.RejectBuckets). Read after a count: "18 too short". */
export const QUICK_REJECT_TEXT: readonly LocEntry[] = [
  ["SkiResort.Hub.QUICK_REJECT[TooShort]", "too short"],
  ["SkiResort.Hub.QUICK_REJECT[Overlap]", "overlap other trails"],
  ["SkiResort.Hub.QUICK_REJECT[Edge]", "too close to the edge"],
  ["SkiResort.Hub.QUICK_REJECT[Blocked]", "blocked by other areas"],
  ["SkiResort.Hub.QUICK_REJECT[Narrow]", "too narrow"],
  ["SkiResort.Hub.QUICK_REJECT[Twisted]", "too twisted"],
  ["SkiResort.Hub.QUICK_REJECT[Flat]", "too flat"],
  ["SkiResort.Hub.QUICK_REJECT[Other]", "other reasons"],
];

/* The site verdict, index = QuickRunsState.siteTier - 1 (QuickRunsRules.SiteTier Gentle .. Beyond). {N} = the mean grade in percent.
   The same text is the tool tooltip's (SkiResort.Tooltip.QUICK_SITE[*]). */
export const QUICK_SITE_TEXT: readonly LocEntry[] = [
  ["SkiResort.Tooltip.QUICK_SITE[Gentle]", "Gentle slope, {N} average: green and blue trails."],
  ["SkiResort.Tooltip.QUICK_SITE[Steep]", "Steep slope, {N} average: mostly blue and black trails."],
  ["SkiResort.Tooltip.QUICK_SITE[VerySteep]", "Very steep, {N} average: mostly black trails, few greens."],
  ["SkiResort.Tooltip.QUICK_SITE[Beyond]", "Steeper than any real ski area, {N} average: black and double black trails only."],
];

/* SEASON_HINT words, index = SEASON_HINT value (0 None = no text). */
export const SEASON_HINT_TEXT: ReadonlyArray<LocEntry | null> = [
  null,
  ["SkiResort.Hub.SEASON_HINT[SnowSeason]", "Snow season"],
  ["SkiResort.Hub.SEASON_HINT[SnowGunsOnly]", "Snow guns only"],
  ["SkiResort.Hub.SEASON_HINT[Thawing]", "Thawing"],
  ["SkiResort.Hub.SEASON_HINT[WaitingForSnow]", "Waiting for snow"],
  ["SkiResort.Hub.SEASON_HINT[TooWarm]", "Too warm for snow"],
  ["SkiResort.Hub.SEASON_HINT[GatingOff]", "Trails open without snow"],
  ["SkiResort.Hub.SEASON_HINT[ClosedForSummer]", "Closed for the summer"],
];

/*
 * SEASON_TIP, index = SEASON_HINT value (None and GatingOff: none. STATUS_TIP_GATING says it). Each tip says what C#
 * HubRules.Season read: the 24-hour mean at the top for natural snow, and the live gun gates ("snow guns running now").
 */
export const SEASON_TIP_TEXT: ReadonlyArray<LocEntry | null> = [
  null,
  ["SkiResort.Hub.SEASON_TIP[SnowSeason]", "At or below freezing: natural snow can fall."],
  ["SkiResort.Hub.SEASON_TIP[SnowGunsOnly]", "It is above freezing, but the snow guns are running."],
  ["SkiResort.Hub.SEASON_TIP[Thawing]", "Above freezing and no snow gun running. Trails stay open on the snow that is left."],
  ["SkiResort.Hub.SEASON_TIP[WaitingForSnow]", "Cold enough for snow or snow guns, but no trail has enough snow yet."],
  ["SkiResort.Hub.SEASON_TIP[TooWarm]", "Too warm for snow guns. Trails reopen when it cools."],
  ["SkiResort.Hub.SEASON_TIP[ClosedForSummer]", "No trail is open and it is too warm for snow guns: off-season. Trails reopen when it cools."],
  null,
];

/* LIFT_STATUS words, index = LIFT_STATUS value. */
export const LIFT_STATUS_TEXT: readonly LocEntry[] = [
  ["SkiResort.Hub.LIFT_STATUS[Running]", "Open"],
  ["SkiResort.Hub.LIFT_STATUS[NoPower]", "No power"],
  ["SkiResort.Hub.LIFT_STATUS[ChairsStopped]", "Chairs stopped"],
  ["SkiResort.Hub.LIFT_STATUS[SectionMissing]", "Section missing"],
  ["SkiResort.Hub.LIFT_STATUS[Unfinished]", "Unfinished"],
  ["SkiResort.Hub.LIFT_STATUS[Closed]", "Closed"], // held still while its ski area has no open run; also any lift that takes no riders now
];

/* a closed lift row's word for a hazard (hubRules.liftRowShown): a storm hold, a slide's debris. */
export const LIFT_ROW_STORM: LocEntry = ["SkiResort.Hub.LIFT_STATUS[Storm]", "Storm"];
export const LIFT_ROW_DEBRIS: LocEntry = ["SkiResort.Hub.LIFT_STATUS[Debris]", "Debris"];

export function liftStatusEntry(status: number): LocEntry {
  return status >= 0 && status < LIFT_STATUS_TEXT.length ? LIFT_STATUS_TEXT[status] : LIFT_STATUS_TEXT[4];
}

/* What the skier of the skier card does, index = C# SkierDoing. Each stands alone: the place name follows as the row's value, or is missing. */
export const SKIER_DOING_TEXT: readonly (LocEntry | null)[] = [
  null,
  ["SkiResort.Hub.SKIER_DOING[ToLodge]", "On the way to the lodge"],
  ["SkiResort.Hub.SKIER_DOING[AtLodge]", "In the lodge"],
  ["SkiResort.Hub.SKIER_DOING[WalkToLift]", "Walking to the lift"],
  ["SkiResort.Hub.SKIER_DOING[InLine]", "In line"],
  ["SkiResort.Hub.SKIER_DOING[OnLift]", "On the lift"],
  ["SkiResort.Hub.SKIER_DOING[Skiing]", "On the trail"],
  ["SkiResort.Hub.SKIER_DOING[SkiToLift]", "Heading to the lift"],
  ["SkiResort.Hub.SKIER_DOING[LineDown]", "In line to ride down"],
  ["SkiResort.Hub.SKIER_DOING[RideDown]", "Riding down"],
  ["SkiResort.Hub.SKIER_DOING[WalkToLunch]", "Walking to lunch"],
  ["SkiResort.Hub.SKIER_DOING[Lunch]", "At lunch"],
  ["SkiResort.Hub.SKIER_DOING[BackToLodge]", "Back to the lodge"],
  ["SkiResort.Hub.SKIER_DOING[Home]", "On the way home"],
  ["SkiResort.Hub.SKIER_DOING[WaitFamily]", "Waiting for the family"],
  ["SkiResort.Hub.SKIER_DOING[Break]", "Taking a break"],
  ["SkiResort.Hub.SKIER_DOING[Fell]", "Getting up after a fall"],
];

/* What the skier of the skier card came in with, index = C# SkierTicket. */
export const SKIER_TICKET_TEXT: readonly (LocEntry | null)[] = [
  null,
  ["SkiResort.Hub.SKIER_TICKET[Ticket]", "Lift ticket"],
  ["SkiResort.Hub.SKIER_TICKET[SeasonPass]", "Season pass"],
  ["SkiResort.Hub.SKIER_TICKET[DestinationPass]", "Destination pass"],
  ["SkiResort.Hub.SKIER_TICKET[ParkEntry]", "Park entry fee"],
];

/* A listed rider's state word, index = RIDER_STATE value (Line, Chair, Holding). The list holds only these three. */
export const RIDER_STATE_TEXT: readonly LocEntry[] = [
  ["SkiResort.Hub.RIDER_STATE[Line]", "In line"],
  ["SkiResort.Hub.RIDER_STATE[Chair]", "Riding"],
  ["SkiResort.Hub.RIDER_STATE[Holding]", "Waiting"],   // its chair was removed: it waits at the station and boards first
];

export function riderStateEntry(state: number): LocEntry {
  return state >= 0 && state < RIDER_STATE_TEXT.length ? RIDER_STATE_TEXT[state] : RIDER_STATE_TEXT[1];
}

/* A run's features as one name (sentence case): by RunKind for the draw tiles, runFeaturesEntry for a built run. */
export const RUN_TYPE: Readonly<Record<RunKind, LocEntry>> = {
  0: ["SkiResort.Hub.RUN_TYPE[Groomed]", "Groomed"],
  1: ["SkiResort.Hub.RUN_TYPE[Snowmaking]", "Groomed, snowmaking"],
  2: ["SkiResort.Hub.RUN_TYPE[Night]", "Groomed, snowmaking, lit"],
  3: ["SkiResort.Hub.RUN_TYPE[Natural]", "Natural"],
  4: ["SkiResort.Hub.RUN_TYPE[CatTrack]", "Cat track"],
};
const RUN_TYPE_LIT: LocEntry = ["SkiResort.Hub.RUN_TYPE[Lit]", "Groomed, lit"];

/* A built run's features from its kind and sliders. A piste of a groomed look is groomed. It is snowmaking while its guns are on, and lit
 * while its lights are on (RunRow gunSpacingM / lightSpacingM, 0 = off). */
export function runFeaturesEntry(kind: RunKind, gunSpacingM: number, lightSpacingM: number): LocEntry {
  if (kind === 3 || kind === 4) return RUN_TYPE[kind];
  const snow = gunSpacingM > 0, lit = lightSpacingM > 0;
  return snow ? RUN_TYPE[lit ? 2 : 1] : lit ? RUN_TYPE_LIT : RUN_TYPE[0];
}

/* Footer line 2 short hint of a run tile, by RunKind. */
export const BUILD_SHORT_RUN: Readonly<Record<RunKind, LocEntry>> = {
  0: ["SkiResort.Hub.BUILD_SHORT[Groomed]", "Snow laid whenever it freezes. Scores more on easy trails."],
  1: ["SkiResort.Hub.BUILD_SHORT[Snowmaking]", "Snow guns open it earlier and keep it open longer."],
  2: ["SkiResort.Hub.BUILD_SHORT[Night]", "Floodlit snowmaking trail: scores 25% more."],
  3: ["SkiResort.Hub.BUILD_SHORT[Natural]", "Natural snow only, no upkeep. Easy trails score less."],
  4: ["SkiResort.Hub.BUILD_SHORT[CatTrack]", "Always green. Counts as a quarter trail."],
};

/*
 * Footer idle line by hubRules.nextVariant: one fact. The numbered tiles and the dot show what comes next (no "Next:" order). The sign
 * step's fact is BUILD_HINT_SIGN (no own key). The lodge step has a distance, so it is HUB_FMT.nextLodge (a LocText in BuildStrip).
 */
export const NEXT_LINE1: Readonly<Record<Exclude<NextVariant, "lodge">, LocEntry | null>> = {
  sign: HUB_LOC.buildHintSign,
  unlinked: ["SkiResort.Hub.NEXT[Unlinked]", "Trails and lifts join the nearest Welcome Sign in range."],
  lift: ["SkiResort.Hub.NEXT[Lift]", "To score trails in full, build a lift to their tops."],
  run: ["SkiResort.Hub.NEXT[Run]", "Natural trails have no upkeep. The others pay upkeep per hectare."],
  done: null,
};
/*
 * `Assets.NAME[<prefab>]` of the non-run build items. Runs use RUN_TYPE. The run assets are Title Case, so a run asset name
 * here would fail R4.
 */
export const ASSET_NAME: Readonly<Partial<Record<BuildItemId, LocEntry>>> = {
  sign: ["Assets.NAME[SkiResortGate]", "Ski Area Welcome Sign"],
  safetyFence: ["Assets.NAME[SkiSafetyFence]", "Safety Net Fence"],
  ropeLine: ["Assets.NAME[SkiRopeLine]", "Rope Line"],
  snowShed08: ["Assets.NAME[SkiSnowShed08]", "Snow Shed: Path or Track (8 m)"],
  snowShed16: ["Assets.NAME[SkiSnowShed16]", "Snow Shed: Small Road (16 m)"],
  snowShed24: ["Assets.NAME[SkiSnowShed24]", "Snow Shed: Medium Road (24 m)"],
  lodge: ["Assets.NAME[SkiAFrameDayLodge]", "A-Frame Day Lodge"],
  lodgeHut: ["Assets.NAME[SkiLodgeHut]", "Mountain Hut"],
  lodgeMid: ["Assets.NAME[SkiLodgeMid]", "Chalet Lodge"],
  lodgeSummit: ["Assets.NAME[SkiLodgeSummit]", "Swanky Summit Lodge"],
  lodgeGrand: ["Assets.NAME[SkiLodgeGrand]", "Swanky Grand Lodge"],
  busDepot: ["Assets.NAME[SkiBusDepot]", "Ski Bus Depot"],
  school: ["Assets.NAME[SkiSchool]", "Ski School"],
  patrolHut: ["Assets.NAME[SkiPatrolHut]", "Ski Patrol Hut"],
  patrolHQ: ["Assets.NAME[SkiPatrolHQ]", "Ski Patrol HQ"],
  groomingShed: ["Assets.NAME[SkiGroomingShed]", "Ski Grooming Shed"],
  pumpHouse: ["Assets.NAME[SkiPumpHouse]", "Ski Pump House"],
  avalancheCannon: ["Assets.NAME[SkiAvalancheCannon]", "Avalanche Cannon"],
  lift: ["Assets.NAME[SkiChairliftHV]", "Fixed-Grip Triple Chairlift"],
  // Every station says its lift type and its end ("<lift type>: <end>"). The tram's are terminals, never "Tram Station". A
  // tile's footer line 1 is "{NAME} · {COST}", one nowrap ellipsis line (hub.module.scss .buildStatusLine). The longest name is
  // 39 characters.
  baseStation:["Assets.NAME[SkiBaseStationBuilding]", "Fixed-Grip Chairlift: Base Station"],
  topStation: ["Assets.NAME[SkiTopStationBuilding]", "Fixed-Grip Chairlift: Top Station"],
  liftDetachable: ["Assets.NAME[SkiDetachableHV]", "Detachable Quad Chairlift"],
  baseStationDetachable: ["Assets.NAME[SkiDQBaseStationBuilding]", "Detachable Quad Chairlift: Base Station"],
  topStationDetachable: ["Assets.NAME[SkiDQTopStationBuilding]", "Detachable Quad Chairlift: Top Station"],
  liftGondola: ["Assets.NAME[SkiGondolaHV]", "Gondola"],
  baseStationGondola: ["Assets.NAME[SkiGondolaBaseStationBuilding]", "Gondola: Base Station"],
  topStationGondola: ["Assets.NAME[SkiGondolaTopStationBuilding]", "Gondola: Top Station"],
  liftTram: ["Assets.NAME[SkiTramHV]", "Aerial Tram"],
  baseStationTram: ["Assets.NAME[SkiTramBaseStationBuilding]", "Aerial Tram: Base Terminal"],
  topStationTram: ["Assets.NAME[SkiTramTopStationBuilding]", "Aerial Tram: Top Terminal"],
  liftTbar: ["Assets.NAME[SkiTBarHV]", "T-Bar"],
  baseStationTbar: ["Assets.NAME[SkiTBarBaseStationBuilding]", "T-Bar: Base Station"],
  topStationTbar: ["Assets.NAME[SkiTBarTopStationBuilding]", "T-Bar: Top Station"],
};

/*
 * The build dock's Type chips (the Lifts family) and the Lifts view's type line, by LiftRow.type (LIFT_TYPE_IDS, an unknown id draws no word).
 * Sentence case like RUN_TYPE.
 */
export const LIFT_TYPE: Readonly<Record<string, LocEntry>> = {
  fixedGrip: ["SkiResort.Hub.LIFT_TYPE[fixedGrip]", "Fixed-grip"],
  detachable: ["SkiResort.Hub.LIFT_TYPE[detachable]", "Detachable"],
  gondola: ["SkiResort.Hub.LIFT_TYPE[gondola]", "Gondola"],
  tram: ["SkiResort.Hub.LIFT_TYPE[tram]", "Tram"],
  tbar: ["SkiResort.Hub.LIFT_TYPE[tbar]", "T-bar"],
};

/* Our own lodge BUILDINGS by short name, by build item id: the Buildings tab's lodge chips and tiles, and the rows of the area's own
   lodges (car spaces, "No parking: Chalet 2"). A merged city building is never named this way. */
export const LODGE_BUILDING: Readonly<Partial<Record<BuildItemId, LocEntry>>> = {
  lodge: ["SkiResort.Hub.LODGE_BUILDING[lodge]", "A-frame"],
  lodgeHut: ["SkiResort.Hub.LODGE_BUILDING[lodgeHut]", "Hut"],
  lodgeMid: ["SkiResort.Hub.LODGE_BUILDING[lodgeMid]", "Chalet"],
  lodgeSummit: ["SkiResort.Hub.LODGE_BUILDING[lodgeSummit]", "Summit"],
  lodgeGrand: ["SkiResort.Hub.LODGE_BUILDING[lodgeGrand]", "Grand"],
};

/* the word of a Buildings row (buildingRules.BuildingWord): the binding's state, Full for an open lodge whose
   seats are all taken. */
export const BUILDING_WORD: Readonly<Record<BuildingWord, LocEntry>> = {
  open: ["SkiResort.Hub.BUILDING_WORD[Open]", "Open"],
  full: ["SkiResort.Hub.BUILDING_WORD[Full]", "Full"],
  closed: ["SkiResort.Hub.BUILDING_WORD[Closed]", "Closed"],
  off: ["SkiResort.Hub.BUILDING_WORD[Off]", "Deactivated"],
  destroyed: ["SkiResort.Hub.BUILDING_WORD[Destroyed]", "Destroyed"],
  notCounted: ["SkiResort.Hub.BUILDING_WORD[NotCounted]", "Not counted"],
};

/* The lodge TIERS by role name, keyed by the tier's build item id (SkiCatalog.Lodges order: day lodge, warming hut,
   base lodge, mountain restaurant, flagship lodge). A tier is what a lodge does for the score. A merged building takes a tier, so
   the building card, the Buildings view and the receipt's best tier use these words, never a building's name. */
export const LODGE_TIER: Readonly<Partial<Record<BuildItemId, LocEntry>>> = {
  lodge: ["SkiResort.Hub.LODGE_TIER[lodge]", "Day lodge"],
  lodgeHut: ["SkiResort.Hub.LODGE_TIER[lodgeHut]", "Warming hut"],
  lodgeMid: ["SkiResort.Hub.LODGE_TIER[lodgeMid]", "Base lodge"],
  lodgeSummit: ["SkiResort.Hub.LODGE_TIER[lodgeSummit]", "Mountain restaurant"],
  lodgeGrand: ["SkiResort.Hub.LODGE_TIER[lodgeGrand]", "Flagship lodge"],
};

/* the build half's five families (hubRules.BUILD_FAMILIES), sentence case: the grid's labels. */
export const BUILD_FAMILY_NAME: Readonly<Record<string, LocEntry>> = {
  lifts: ["SkiResort.Hub.BUILD_FAMILY[Lifts]", "Lifts"],
  trails: ["SkiResort.Hub.BUILD_FAMILY[Trails]", "Trails"],
  lodges: ["SkiResort.Hub.BUILD_FAMILY[Lodges]", "Lodges"],
  services: ["SkiResort.Hub.BUILD_FAMILY[Services]", "Services"],
  safety: ["SkiResort.Hub.BUILD_FAMILY[Safety]", "Safety"],
};
/* the status line's key hint words (hubRules.toolKeyHints KeyHint.word): one word after its key cap or mouse glyph. */
export const KEY_WORD: Readonly<Record<string, LocEntry>> = {
  draw: ["SkiResort.Hub.KEY_WORD[Draw]", "Draw"],
  width: ["SkiResort.Hub.KEY_WORD[Width]", "Width"],
  stepBack: ["SkiResort.Hub.KEY_WORD[StepBack]", "Step back"],
  undo: ["SkiResort.Hub.KEY_WORD[Undo]", "Undo"],
  paint: ["SkiResort.Hub.KEY_WORD[Paint]", "Paint"],
  cut: ["SkiResort.Hub.KEY_WORD[Cut]", "Cut"],
  size: ["SkiResort.Hub.KEY_WORD[Size]", "Size"],
  feature: ["SkiResort.Hub.KEY_WORD[Feature]", "Feature"],
  place: ["SkiResort.Hub.KEY_WORD[Place]", "Place"],
  remove: ["SkiResort.Hub.KEY_WORD[Remove]", "Remove"],
  back: ["SkiResort.Hub.KEY_WORD[Back]", "Back"],
  apply: ["SkiResort.Hub.KEY_WORD[Apply]", "Apply"],
  density: ["SkiResort.Hub.KEY_WORD[Density]", "Density"],
  target: ["SkiResort.Hub.KEY_WORD[Target]", "Target"],
  corner: ["SkiResort.Hub.KEY_WORD[Corner]", "Corner"],
  scan: ["SkiResort.Hub.KEY_WORD[Scan]", "Scan"],
  tower: ["SkiResort.Hub.KEY_WORD[Tower]", "Tower"],
  towerOff: ["SkiResort.Hub.KEY_WORD[TowerOff]", "Tower off"],
  build: ["SkiResort.Hub.KEY_WORD[Build]", "Build"],
  station: ["SkiResort.Hub.KEY_WORD[Station]", "Station"],
  rotate: ["SkiResort.Hub.KEY_WORD[Rotate]", "Rotate"],
};
/*
 * A tile's visible label by its role: base / top / line (every lift type), sign, lodge (the chosen tier), school, patrolHut,
 * patrolHQ, and the four run kinds. These are short, because the Runs tab already says "run". The tooltip and footer keep RUN_TYPE.
 */
export const BUILD_LABEL: Readonly<Record<string, LocEntry>> = {
  base: ["SkiResort.Hub.BUILD_LABEL[Base]", "Base"],
  top: ["SkiResort.Hub.BUILD_LABEL[Top]", "Top"],
  line: ["SkiResort.Hub.BUILD_LABEL[Line]", "Lift"],
  liftParts: ["SkiResort.Hub.BUILD_LABEL[LiftParts]", "Parts"],
  fence: ["SkiResort.Hub.BUILD_LABEL[Fence]", "Fence"],   // the Safety family's ONE fence tile
  safetyFence: ["SkiResort.Hub.BUILD_LABEL[SafetyNet]", "Safety net"],   // the dock's Type chips of the fence
  ropeLine: ["SkiResort.Hub.BUILD_LABEL[RopeLine]", "Rope line"],
  lodge: ["SkiResort.Hub.BUILD_LABEL[Lodge]", "Lodge"],
  depot: ["SkiResort.Hub.BUILD_LABEL[Depot]", "Bus depot"],
  school: ["SkiResort.Hub.BUILD_LABEL[School]", "School"],
  patrolHut: ["SkiResort.Hub.BUILD_LABEL[PatrolHut]", "Patrol hut"],
  patrolHQ: ["SkiResort.Hub.BUILD_LABEL[PatrolHQ]", "Patrol HQ"],
  groomingShed: ["SkiResort.Hub.BUILD_LABEL[GroomingShed]", "Grooming shed"],
  pumpHouse: ["SkiResort.Hub.BUILD_LABEL[PumpHouse]", "Pump house"],
  cannon: ["SkiResort.Hub.BUILD_LABEL[Cannon]", "Cannon"],   // the tile: the full name shrinks to an unreadable size
  cannonRow: ["SkiResort.Hub.BUILD_LABEL[CannonRow]", "Avalanche cannon"],   // the Buildings view
  shed: ["SkiResort.Hub.BUILD_LABEL[Shed]", "Snow shed"],   // the Safety family's ONE shed tile
  snowShed08: ["SkiResort.Hub.BUILD_LABEL[Shed08]", "8 m"],   // the dock's Width chips (the class widths of the asset names)
  snowShed16: ["SkiResort.Hub.BUILD_LABEL[Shed16]", "16 m"],
  snowShed24: ["SkiResort.Hub.BUILD_LABEL[Shed24]", "24 m"],
  run3: ["SkiResort.Hub.BUILD_LABEL[Natural]", "Natural"],
  run0: ["SkiResort.Hub.BUILD_LABEL[Groomed]", "Trail"],
  run1: ["SkiResort.Hub.BUILD_LABEL[Snowmaking]", "Snowmaking"],
  run2: ["SkiResort.Hub.BUILD_LABEL[Night]", "Night"],
  // the tool tiles (buildItems.ts TOOL_TILE_GLYPH): Trees and Planner in Trails, Merge in Lodges
  trees: ["SkiResort.Hub.BUILD_LABEL[Trees]", "Trees"],
  planner: ["SkiResort.Hub.BUILD_LABEL[Planner]", "Planner"],
  merge: ["SkiResort.Hub.BUILD_LABEL[Merge]", "As lodge"],
  signs: ["SkiResort.Hub.BUILD_LABEL[Signs]", "Signs"],   // the Safety family's Signs tile
};

/* Band names (the drawing tooltip's keys), index = band 0..4. */
export const BAND_NAME: readonly LocEntry[] = [
  ["SkiResort.SlopeBand[Flat]", "Flat (too gentle to rate)"],
  ["SkiResort.SlopeBand[Green]", "Green circle"],
  ["SkiResort.SlopeBand[Blue]", "Blue square"],
  ["SkiResort.SlopeBand[Black]", "Black diamond"],
  ["SkiResort.SlopeBand[DoubleBlack]", "Double black diamond"],
];

/* European class names, index = units.ts EU_CLASS (C# DisplayUnits.EuClassKey). Flat keeps the band's name. */
export const EU_CLASS_NAME: readonly LocEntry[] = [
  ["SkiResort.SlopeBand[Flat]", "Flat (too gentle to rate)"],
  ["SkiResort.EuClass[Green]", "Green piste"],
  ["SkiResort.EuClass[Blue]", "Blue piste"],
  ["SkiResort.EuClass[Red]", "Red piste"],
  ["SkiResort.EuClass[Black]", "Black piste"],
  ["SkiResort.EuClass[Route]", "Ski route"],
];

/* The Signs dock's kind names (bindings.ts SignToolState.kinds). A marker reads its rating's name (BAND_NAME, EU_CLASS_NAME). */
const SIGN_KIND_NAME: Readonly<Record<string, LocEntry>> = {
  naGreen: BAND_NAME[1], naBlue: BAND_NAME[2], naBlack: BAND_NAME[3], naDouble: BAND_NAME[4],
  euGreen: EU_CLASS_NAME[1], euBlue: EU_CLASS_NAME[2], euRed: EU_CLASS_NAME[3], euBlack: EU_CLASS_NAME[4], euRoute: EU_CLASS_NAME[5],
  caution: ["SkiResort.Hub.SIGN_KIND[Caution]", "Caution"],
  slow: ["SkiResort.Hub.SIGN_KIND[Slow]", "Slow"],
  merge: ["SkiResort.Hub.SIGN_KIND[Merge]", "Merge"],
  rope: ["SkiResort.Hub.SIGN_KIND[Rope]", "Rope line"],
};
/** A sign kind's name; an unknown id (a newer C#) reads as its id. */
export function signKindEntry(id: string): LocEntry {
  return SIGN_KIND_NAME[id] ?? ["", id];
}

export function euClassEntry(euClass: number): LocEntry {
  return EU_CLASS_NAME[euClass] ?? HUB_LOC.pending;
}

/** The name of a run's rating: the band (North American), or in European grading the class of the band and its crux (units.ts
 *  euClassOf). Pending and cannot be rated are the same in both. */
export function bandEntry(band: number, scheme?: number, gradePct?: number): LocEntry {
  if (band === BAND.Unrateable) return HUB_LOC.unrateable;
  if (!(band >= BAND.Flat && band <= BAND.DoubleBlack)) return HUB_LOC.pending;
  return scheme !== undefined && isEuropean(scheme) ? EU_CLASS_NAME[euClassOf(band, gradePct)] : BAND_NAME[band];
}

/* Glade level names, index = level 1..8 (0 unused). */
export const LEVEL_NAME: readonly LocEntry[] = [
  ["SkiResort.GladeTooltip.LEVEL_NAME[1]", "Clear"],
  ["SkiResort.GladeTooltip.LEVEL_NAME[1]", "Clear"],
  ["SkiResort.GladeTooltip.LEVEL_NAME[2]", "Scattered trees"],
  ["SkiResort.GladeTooltip.LEVEL_NAME[3]", "Sparse"],
  ["SkiResort.GladeTooltip.LEVEL_NAME[4]", "Open glade"],
  ["SkiResort.GladeTooltip.LEVEL_NAME[5]", "Glade"],
  ["SkiResort.GladeTooltip.LEVEL_NAME[6]", "Open forest"],
  ["SkiResort.GladeTooltip.LEVEL_NAME[7]", "Forest"],
  ["SkiResort.GladeTooltip.LEVEL_NAME[8]", "Thick forest"],
];

export function gladeLevelEntry(level: number): LocEntry {
  return LEVEL_NAME[clampGladeLevel(level)];
}

/* Keys C# sends as data (build[].reason, build[].hint, glade.reason). */
export const SENT_KEYS: readonly LocEntry[] = [
  ["SkiResort.Hub.REASON[Locked]", "Not unlocked yet"],
  ["SkiResort.Hub.REASON[NoSign]", "Place a Ski Area Welcome Sign first"],
  ["SkiResort.Hub.REASON[Missing]", "Asset not found: is the Modular Ski Resort asset pack installed?"],
  // reason byte 4, on the shown ski area's sign
  ["SkiResort.Hub.REASON[AlreadyBuilt]", "Already built at this ski area"],
  ["SkiResort.Hub.HINT[LiftNoPair]", "A lift line needs both stations: a base and a top station."],
  ["SkiResort.Hub.GLADE_REASON[Disabled]", "The tree tool hit an error and is off until the next load. Details are in the mod log."],
  ["SkiResort.Hub.GLADE_REASON[NotInGame]", "The tree tool works in a loaded city only."],
  ["SkiResort.Hub.GLADE_REASON[NoRuns]", "The ski trail assets were not found: is the asset pack installed?"],
  ["SkiResort.Hub.GLADE_REASON[NoSpecies]", "No tree species to plant were found."],
  // the Quick runs tool: quickRuns.reason / status / warnings / notice
  ["SkiResort.Hub.QUICK_REASON[Off]", "Resort Planner is off. Its switch is in Options > Modular Ski Resort > Building."],
  ["SkiResort.Hub.QUICK_REASON[NotArmed]", "Available once a city is loaded."],
  ["SkiResort.Hub.QUICK_REASON[Disabled]", "The Resort Planner hit an error and is off until the next load. Details are in the mod log."],
  ["SkiResort.Tooltip.QUICK_STATUS[BadInput]", "The region could not be read. Draw it again."],
  ["SkiResort.Tooltip.QUICK_STATUS[TooSmall]", "Too small for a trail."],
  ["SkiResort.Tooltip.QUICK_STATUS[Blocked]", "Most of the region is taken by other areas or land the city does not own."],
  ["SkiResort.Tooltip.QUICK_STATUS[NoVertical]", "Too little vertical for ski trails."],
  ["SkiResort.Tooltip.QUICK_STATUS[OutsideTiles]", "Partly outside the city's map tiles: no trails can go there."],
  ["SkiResort.Tooltip.QUICK_STATUS[AllCliff]", "Mostly cliff: no trail can reach the bottom."],
  ["SkiResort.Tooltip.QUICK_STATUS[TooFlat]", "Too flat for ski trails."],
  ["SkiResort.Tooltip.QUICK_STATUS[NoRuns]", "No trail fits this region. Try another shape."],
  ["SkiResort.Tooltip.QUICK_STATUS[ScanFailed]", "The scan failed and nothing was planned. The mod log folder has the error and the input."],
  ["SkiResort.Tooltip.QUICK_WARN[FewRuns]", "Fewer than 2 trails fit here."],
  ["SkiResort.Tooltip.QUICK_WARN[NoGreen]", "No green trails: too steep, or too little gentle ground at the bottom."],
  ["SkiResort.Tooltip.QUICK_WARN[NoBlue]", "No blue trails: the slope gives none."],
  ["SkiResort.Tooltip.QUICK_WARN[NoBlack]", "No black trails fit this slope."],
  ["SkiResort.Tooltip.QUICK_WARN[NoEasyWayHome]", "A lift top here has no green way down."],
  ["SkiResort.Tooltip.QUICK_WARN[OverWater]", "A trail crosses water."],
  ["SkiResort.Tooltip.QUICK_WARN[NoFlatRunout]", "No gentle runout at the bottom of the slope."],
  ["SkiResort.Tooltip.QUICK_WARN[MixShort]", "Fewer trails of some colors than the planner aimed for."],
  ["SkiResort.Tooltip.QUICK_WARN[CrossesCatTrack]", "A trail crosses a cat track."],
  ["SkiResort.Tooltip.QUICK_WARN[PartlyBlocked]", "Part of the region is taken by other areas or land the city does not own."],
  ["SkiResort.Tooltip.QUICK_WARN[MoneyShort]", "Not enough money for the trails and lifts switched on."],
  ["SkiResort.Tooltip.QUICK_WARN[Renumber]", "Trails with default names will be renumbered."],
  ["SkiResort.Tooltip.QUICK_WARN[OtherResort]", "These trails belong to more than one ski area."],
  ["SkiResort.Tooltip.QUICK_WARN[NoSign]", "No Welcome Sign in range: the trails will not count."],
  ["SkiResort.Tooltip.QUICK_NEED_CORNERS", "Click at least three corners first."],
  ["SkiResort.Tooltip.QUICK_NEED_SCAN", "Scan the region first."],
  ["SkiResort.Tooltip.QUICK_RESCANNED", "The map changed since the scan: scanned again. Check the preview and build again."],
  ["SkiResort.Tooltip.QUICK_NOTHING_ENABLED", "Every trail is left out: click a trail to take it back."],
  ["SkiResort.Tooltip.QUICK_DROPPED", "The game refused some trails: they are red and left out. Building the rest."],
  ["SkiResort.Tooltip.QUICK_REFUSED", "Nothing was built: the game refused the red trails. Build again to try the rest."],
  ["SkiResort.Tooltip.QUICK_BUILT", "Trails built."],
  ["SkiResort.Tooltip.QUICK_STOPPED", "Stopped. Built trails stay. Undo removes them."],
  ["SkiResort.Tooltip.QUICK_PARTIAL", "The game refused some trails. Undo removes what was built."],
  ["SkiResort.Tooltip.QUICK_UNDONE", "The build was undone and its fee refunded."],
  ["SkiResort.Tooltip.QUICK_UNDONE_RESCAN", "Build undone, fee refunded. Scanning again."],
  ["SkiResort.Tooltip.QUICK_NOTHING_TO_UNDO", "Nothing to undo."],
  ["SkiResort.Tooltip.QUICK_RUNS_MISSING", "The ski trail assets did not load: check that the mod is installed completely."],
  ["SkiResort.Tooltip.QUICK_TREES_OFF", "Turn the tree filler on first."],
  ["SkiResort.Tooltip.QUICK_TREES_COMPLETE", "Nothing to plant: the region already has this many trees."],
  ["SkiResort.Tooltip.QUICK_TREES_UNDONE", "The planted trees were removed."],
  ["SkiResort.Tooltip.QUICK_TREES_BLOCKED", "The game refuses some of these trees: planting stopped. Trees planted before stay."],
  ["SkiResort.Tooltip.QUICK_TREES_STOPPED", "Planting stopped. Planted trees stay. Undo trees removes them."],
  ["SkiResort.Tooltip.QUICK_TREES_PLANTED", "Trees planted."],
  ["SkiResort.Tooltip.QUICK_NO_SPECIES", "No tree species of this kind were found."],
  // Resort Planner v2: planLifts[].homeKey, pods[].homeKey / classKey, and the planner warnings
  ["SkiResort.Tooltip.QUICK_VERDICT[Green]", "Green way home"],
  ["SkiResort.Tooltip.QUICK_VERDICT[Blue]", "Blue way home"],
  ["SkiResort.Tooltip.QUICK_VERDICT[Black]", "Black only"],
  ["SkiResort.Tooltip.QUICK_VERDICT[DoubleBlack]", "Double black only"],
  ["SkiResort.Tooltip.QUICK_VERDICT[Download]", "No way down on skis"],
  ["SkiResort.Tooltip.QUICK_CLASS[Flat]", "Flat"],
  ["SkiResort.Tooltip.QUICK_CLASS[Marginal]", "Nearly flat"],
  ["SkiResort.Tooltip.QUICK_CLASS[Beginner]", "Beginner"],
  ["SkiResort.Tooltip.QUICK_CLASS[Intermediate]", "Intermediate"],
  ["SkiResort.Tooltip.QUICK_CLASS[Advanced]", "Advanced"],
  ["SkiResort.Tooltip.QUICK_CLASS[Expert]", "Expert"],
  ["SkiResort.Tooltip.QUICK_CLASS[Cliff]", "Cliff"],
  ["SkiResort.Tooltip.QUICK_WARN[NoLiftSite]", "No lift fits this region: too steep or rough, or no flat spot for a station."],
  ["SkiResort.Tooltip.QUICK_WARN[Download]", "Some lift tops have no way down on skis."],
  ["SkiResort.Tooltip.QUICK_WARN[DeadEnd]", "A trail ends with no lift, trail, cat track or flat ground below it."],
  ["SkiResort.Tooltip.QUICK_WARN[NoWayToBottom]", "Some lifts have no trail or cat track to the bottom of the region."],
  // the plan sheet's reasons (QuickRunsSheetRow.reasonKey) and the notices of a refused lift call (QuickRunsSheet.notice)
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[MONEY]", "the city cannot pay for it"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[POSE]", "the two spots are too close together"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[PREFAB]", "a station asset did not load"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[BASE_OVERLAP]", "the base station spot overlaps something"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[BASE_WATER]", "the base station spot is in water"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[BASE_LAND]", "the base station spot is outside the city's land"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[BASE_OTHER]", "the game refused the base station spot"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[TOP_OVERLAP]", "the top station spot overlaps something (the base station stands)"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[TOP_WATER]", "the top station spot is in water (the base station stands)"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[TOP_LAND]", "the top station spot is outside the city's land (the base station stands)"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[TOP_OTHER]", "the game refused the top station spot (the base station stands)"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[GONE]", "a station was removed"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[STOPPED]", "the build was interrupted"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[LINE_PICK]", "the lift tool could not pick the stations"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[LINE_ABANDONED]", "the lift tool was closed before the line was built"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[LINE_REFUSED]", "the game refused the line"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[PLAN_LOW]", "the line hangs too close to the ground"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[PLAN_STEEP]", "the line is too steep for this lift"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[PLAN_HIGH]", "the line runs too high above the ground"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[PLAN_TRAIN]", "one tower bends the rope more than its wheels can follow"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[PLAN_TRAINS]", "two or more towers bend the rope more than their wheels can follow"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[PLAN_SADDLE]", "one tower bends the rope more than its saddle is built for"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[PLAN_PITCH]", "the rope runs through one tower steeper than this lift type allows"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[PLAN_CLEARANCE]", "the rope leaves one tower steeper than its chairs or cabins clear"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[BUILD_REFUSED]", "the game refused the build"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[WAIT]", "the line did not build on its own"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[ALONG]", "the line runs along another lift"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[CROSS]", "the line crosses another lift where it cannot be built"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[BACKWARD]", "a station faces away from the line"],
  ["SkiResort.Tooltip.QUICK_LIFT_WHY[GAME]", "the game or the lift tool refused it"],
  ["SkiResort.Tooltip.QUICK_LIFTS_NOTICE[Nothing]", "No lift is left to build."],
  ["SkiResort.Tooltip.QUICK_LIFTS_NOTICE[Queued]", "Those lifts are already in the build queue."],
  ["SkiResort.Tooltip.QUICK_LIFTS_NOTICE[Busy]", "Lifts are being built right now."],
  ["SkiResort.Tooltip.QUICK_LIFTS_NOTICE[RunsBusy]", "Lifts build once the planner is no longer scanning, showing a preview or building trails."],
  ["SkiResort.Tooltip.QUICK_LIFTS_NOTICE[Off]", "The lift build is off until the next load. Details are in the mod log."],
];

export function sentKeyEntry(key: string | undefined | null, fallback: LocEntry): LocEntry {
  if (!key) return fallback;
  for (const e of SENT_KEYS) if (e[0] === key) return e;
  return [key, fallback[1]];
}

/*
 * The game's own efficiency factor names: `SelectedInfoPanel.EFFICIENCY_FACTORS[<enum name>]` (EfficiencySection.cs:32-42).
 * We read the English fallbacks from the installed Content/Game/Locale.cok (en-US block). Not our keys: they are not in LocaleEN.cs,
 * and gate R4 does not check them (its key pattern is SkiResort./Assets./SubServices.).
 */
export const EFFICIENCY_FACTOR_FALLBACK: Readonly<Record<string, string>> = {
  ServiceBudget: "Service Budget",
  NotEnoughEmployees: "Not Enough Employees",
  SickEmployees: "Sick Employees",
  EmployeeHappiness: "Employee Happiness",
  ElectricitySupply: "Lack of electricity",
  ElectricityFee: "Electricity fee",
  WaterSupply: "Lack of water",
  DirtyWater: "Polluted water",
  SewageHandling: "Backed up sewer",
  WaterFee: "Water fee",
  Garbage: "Piled up garbage",
  Telecom: "Network Quality",
  Mail: "Mail Handling",
  Disabled: "Disabled",
  Destroyed: "Destroyed",
  Abandoned: "Abandoned",
  Fire: "Fire",
};

/*
 * The labels of a building tile's draw rows, vanilla's own (the asset panel's PrefabUISystem ConsumptionBinder and
 * UpkeepPropertyBinderSystem, PrefabUISystem.cs:539-560 / 626-690). The installed index.js renders each row only when its value
 * is > 0, with units Power / VolumePerMonth / WeightPerMonth / moneyPerMonth. We read the English fallbacks from the installed
 * Content/Game/Locale.cok (en-US). Not our keys: they are not in LocaleEN.cs, and gate R4 does not check them (like factorEntry).
 */
export const DRAW_LABEL = {
  upkeep: ["Properties.UPKEEP", "Upkeep"],
  cost: ["Properties.CONSTRUCTION_COST", "Cost"],   // the game's en-US text (Locale.cok), a net's cost row
  electricity: ["Properties.ELECTRICITY_CONSUMPTION", "Electricity Consumption"],
  water: ["Properties.WATER_CONSUMPTION", "Water Consumption"],
  garbage: ["Properties.GARBAGE_ACCUMULATION", "Garbage Accumulation"],
} as const;

/* The game's text for a factor (unknown name: the raw enum name as the fallback). */
/* the entry of a demand word (hubRules.demandWord). */
const GUESTS_WORD_ENTRY: Readonly<Record<DemandWord, LocEntry>> = {
  unaffected: HUB_LOC.guestsWordUnaffected, high: HUB_LOC.guestsWordHigh, fair: HUB_LOC.guestsWordFair, low: HUB_LOC.guestsWordLow, veryLow: HUB_LOC.guestsWordVeryLow,
};
const BUYERS_WORD_ENTRY: Readonly<Record<DemandWord, LocEntry>> = {
  unaffected: HUB_LOC.buyersWordUnaffected, high: HUB_LOC.buyersWordHigh, fair: HUB_LOC.buyersWordFair, low: HUB_LOC.buyersWordLow, veryLow: HUB_LOC.buyersWordVeryLow,
};
/** The plain words of a demand band: the guests a ticket price turns away ("guests") or the households a pass price puts off ("buyers"). */
export function demandWordEntry(w: DemandWord, who: "guests" | "buyers"): LocEntry {
  return (who === "guests" ? GUESTS_WORD_ENTRY : BUYERS_WORD_ENTRY)[w];
}

export function factorEntry(name: string): LocEntry {
  return [`SelectedInfoPanel.EFFICIENCY_FACTORS[${name}]`, EFFICIENCY_FACTOR_FALLBACK[name] ?? name];
}

/* a skier's level 0..3 (C# SkiCarrierRules tier) by name. "Tier" stays the lodge word (GLOSSARY). */
export const SKIER_LEVEL: readonly LocEntry[] = [
  HUB_LOC.skierLevelBeginner, HUB_LOC.skierLevelIntermediate, HUB_LOC.skierLevelAdvanced, HUB_LOC.skierLevelExpert,
];

/*
 * The game's own education level words, `EducationInfoPanel.LEVEL[<name>]` (the labels of the vanilla Employees section; present in all
 * 12 shipped locales of Content/Game/Locale.cok). Not our keys: they are not in LocaleEN.cs, and gate R4 does not check them (like
 * factorEntry). Index = Employee.m_Level 0..4 (SignPanel.eduJobs / eduFilled). Fallbacks: English.
 */
export const EDUCATION_LEVEL: readonly LocEntry[] = [
  ["EducationInfoPanel.LEVEL[Uneducated]", "Uneducated"],
  ["EducationInfoPanel.LEVEL[Poorly Educated]", "Poorly Educated"],
  ["EducationInfoPanel.LEVEL[Educated]", "Educated"],
  ["EducationInfoPanel.LEVEL[Well Educated]", "Well Educated"],
  ["EducationInfoPanel.LEVEL[Highly Educated]", "Highly Educated"],
];

/*
 * The game's own month names, `Common.MONTH:<0-11>` (an indexed entry: the installed index.js `Common.MONTH:new Ec` builds the
 * id `${id}:${index}`. The vanilla birth-date picker renders index 0 for January). Present in all 12 shipped locales of
 * Content/Game/Locale.cok. Not our keys: they are not in LocaleEN.cs, and gate R4 does not check them (like factorEntry). Fallbacks:
 * English.
 */
const MONTH_FALLBACK: readonly string[] = [
  "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December",
];

/* The month's entry for a CityStats.month index (0..11). null when unknown (-1 or out of range). */
export function monthEntry(month: number): LocEntry | null {
  return Number.isInteger(month) && month >= 0 && month < 12 ? [`Common.MONTH:${month}`, MONTH_FALLBACK[month]] : null;
}

/* The {MONTH} argument: the month `back` months before city.month, translated. It is "–" while the month is not known. */
export function monthName(month: number, t: (e: LocEntry) => string, back = 0): string {
  const e = monthEntry(Number.isInteger(month) && month >= 0 ? (month - back + 12 * 4) % 12 : -1);
  return e ? t(e) : "–";
}

/* Every month's name, translated: width samples for a cell that shows a month. */
export function allMonthNames(t: (e: LocEntry) => string): string[] {
  return MONTH_FALLBACK.map((_, i) => monthName(i, t));
}

/*
 * The game's short month names, `Common.MONTH_SHORT:<0-11>` (the same indexed entry kind as Common.MONTH). The installed index.js has
 * `MONTH_SHORT:new Ec` @444971. The vanilla time-line charts render it with {index} @953286. Locale.cok holds
 * `Common.MONTH_SHORT:9` in all 12 locales: "Oct" in English, "Okt" in German, "10" in the CJK tables. So the index is 0-based
 * like Common.MONTH. The History view's axis labels. Not our keys: they are not in LocaleEN.cs (like monthEntry).
 */
const MONTH_SHORT_FALLBACK: readonly string[] = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

/* The short name of a calendar month 0..11, translated. It is "–" when out of range. The vanilla English short names mix
 * lengths ("June", "July", "Sept" beside "Aug"); a short name that only lengthens the English three letters is cut to them, so every axis
 * label reads three letters in English. Another language's names (not starting with the English three) stay as the game has them. */
export function monthShortName(month: number, t: (e: LocEntry) => string): string {
  if (!(Number.isInteger(month) && month >= 0 && month < 12)) return "–";
  return monthShortCut(t([`Common.MONTH_SHORT:${month}`, MONTH_SHORT_FALLBACK[month]]), MONTH_SHORT_FALLBACK[month]);
}


/* European grading (binding gradeScheme): the variant of every text that names a run color in words, key + "@EU" (src/hub/units.ts
 * schemeEntry). useT, LocText and the icon table pick it while the scheme is European. Mirrored in LocaleEN.cs (gate R4). The European
 * Green band is a green or a blue piste (one score band), so a text about the whole band says "green or blue" and never calls
 * one of the two harder than the other. Class names: EU_CLASS_NAME. Icons need no variant (units.ts schemeIconName). */
export const EU_TEXT_ENTRIES: readonly LocEntry[] = [
  ["SkiResort.Hub.QUICK_KIND_TIP[Snowmaking]@EU", "Green and blue trails that reach the base get snow guns."],
  ["SkiResort.Hub.QUICK_KIND_TIP[Night]@EU", "Up to two base trails, red or easier with the lowest tops, get snow guns and lights."],
  ["SkiResort.Tooltip.QUICK_SITE[Gentle]@EU", "Gentle slope, {N} average: green, blue and red trails."],
  ["SkiResort.Tooltip.QUICK_SITE[Steep]@EU", "Steep slope, {N} average: mostly red and black trails."],
  ["SkiResort.Tooltip.QUICK_SITE[VerySteep]@EU", "Very steep, {N} average: mostly black trails, few green or blue ones."],
  ["SkiResort.Tooltip.QUICK_SITE[Beyond]@EU", "Steeper than any real ski area, {N} average: black trails and ski routes only."],
  ["SkiResort.Tooltip.QUICK_WARN[NoGreen]@EU", "No green or blue trails: too steep, or too little gentle ground at the bottom."],
  ["SkiResort.Tooltip.QUICK_WARN[NoBlue]@EU", "No red trails: the slope gives none."],
  ["SkiResort.Tooltip.QUICK_WARN[NoEasyWayHome]@EU", "A lift top here has no green or blue way down."],
  ["SkiResort.Tooltip.QUICK_VERDICT[Green]@EU", "Green or blue way home"],
  ["SkiResort.Tooltip.QUICK_VERDICT[Blue]@EU", "Red way home"],
  ["SkiResort.Tooltip.QUICK_VERDICT[DoubleBlack]@EU", "Ski route only"],
  ["SkiResort.Tooltip.QUICK_MIX_HONEST@EU", "Terrain: green or blue {G}% · red {B}% · black {K}%"],
  ["SkiResort.Hub.PROBLEM[SchoolNoGreenRun]@EU", "Ski school: no green or blue trail or cat track"],
  ["SkiResort.Hub.PROBLEM[SchoolNoGreenRun.Closed]@EU", "Ski school: no open green or blue trail or cat track"],
  ["SkiResort.Hub.SCHOOL_NO_GREEN@EU", "No green or blue trail or cat track"],
  ["SkiResort.Hub.SCHOOL_NO_OPEN_GREEN@EU", "No open green or blue trail or cat track"],
  ["SkiResort.Hub.ICON[green]@EU", "green or blue"],
  ["SkiResort.Hub.ICON[blue]@EU", "red"],
  ["SkiResort.Hub.ICON[dblack]@EU", "ski route"],
  ["SkiResort.Hub.BUILD_SHORT[School]@EU", "Teaches on green and blue trails and cat tracks."],
  ["SkiResort.Hub.BUILD_SHORT[CatTrack]@EU", "Always green or blue. Counts as a quarter trail."],
];

/** EU_TEXT_ENTRIES by key. */
export const EU_TEXT: Readonly<Record<string, string>> = EU_TEXT_ENTRIES.reduce<Record<string, string>>((m, e) => { m[e[0]] = e[1]; return m; }, {});

/** JoinRefused.why -> its line. TOO_STEEP carries a length: HUB_FMT.joinWhyTooSteep. */
export const JOIN_WHY: Readonly<Record<string, LocEntry>> = {
  GUARD_TOO_LARGE: HUB_LOC.joinWhyGuardTooLarge,
  GUARD_RUN_SHAPE: HUB_LOC.joinWhyGuardRunShape,
  GUARD_CROSSING_STEEP: HUB_LOC.joinWhyGuardCrossingSteep,
  GUARD_CROSSED_RUN_BAND: HUB_LOC.joinWhyGuardCrossedRunBand,
  GUARD_LOT: HUB_LOC.joinWhyGuardLot,
  GUARD_LOT_BANK: HUB_LOC.joinWhyGuardLotBank,
  GUARD_LIFT_LINE: HUB_LOC.joinWhyGuardLiftLine,
  GUARD_LIFT_TOWER: HUB_LOC.joinWhyGuardLiftTower,
  GUARD_WATER: HUB_LOC.joinWhyGuardWater,
  GUARD_OFF_MAP: HUB_LOC.joinWhyGuardOffMap,
  GUARD_CITY_LIMITS: HUB_LOC.joinWhyGuardCityLimits,
  NO_GRADING: HUB_LOC.joinWhyNoGrading,
  TOO_STEEP_SPOT: HUB_LOC.joinWhyTooSteepSpot,
  TERRAIN_UNREAD: HUB_LOC.joinWhyTerrainUnread,
  JOIN_HIGHWAY: HUB_LOC.joinWhyJoinHighway,
  JOIN_SHAPE: HUB_LOC.joinWhyJoinShape,
  JOIN_NONE: HUB_LOC.joinWhyJoinNone,
  NO_MONEY: HUB_LOC.joinWhyNoMoney,
  WRITE_FAILED: HUB_LOC.joinWhyWriteFailed,
};

/** The reasons that read differently on a trail that is no cat track; the others are JOIN_WHY's. */
export const TRAIL_JOIN_WHY: Readonly<Record<string, LocEntry>> = {
  GUARD_CITY_LIMITS: HUB_LOC.trailJoinWhyLand,
  JOIN_SHAPE: HUB_LOC.trailJoinWhyShape,
};
